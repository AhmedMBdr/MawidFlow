using System.Data;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Notifications;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Appointments;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MawidFlow.Infrastructure.Booking;

/// <summary>
/// Transactional EF Core implementation of <see cref="IPublicBookingStore"/> running inside
/// <c>READ COMMITTED</c> transactions and translating PostgreSQL constraint failures via
/// <see cref="PostgresExceptionTranslator"/>.
/// </summary>
public sealed class EfPublicBookingStore(
    AppDbContext db,
    SlotCalculationEngine slotEngine,
    ITemplateRenderer templateRenderer,
    IOptions<MawidFlowOptions> options) : IPublicBookingStore
{
    public async Task<PublicBookingCommitResult> CreatePublicBookingAttemptAsync(
        PublicBookingAttemptInput input,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        try
        {
            var service = await db.Services
                .AsNoTracking()
                .Where(s => s.Id == input.ServiceId)
                .Select(s => new
                {
                    s.Id,
                    s.NameAr,
                    s.NameEn,
                    s.DurationMinutes,
                    s.BufferMinutes,
                    s.Price,
                    s.IsActive
                })
                .SingleOrDefaultAsync(ct);

            var provider = await db.Providers
                .AsNoTracking()
                .Where(p => p.Id == input.ProviderId)
                .Select(p => new
                {
                    p.Id,
                    p.NameAr,
                    p.NameEn,
                    p.IsActive
                })
                .SingleOrDefaultAsync(ct);

            var isLinked = await db.ProviderServices
                .AsNoTracking()
                .AnyAsync(ps => ps.ProviderId == input.ProviderId && ps.ServiceId == input.ServiceId, ct);

            if (service is null || provider is null || !service.IsActive || !provider.IsActive || !isLinked)
            {
                throw new DomainException(DomainErrors.ProviderServiceMismatch());
            }

            var localDate = BusinessTimeConverter.ToBusinessLocalDate(input.StartUtc, input.BusinessTimeZone);
            var dayOfWeek = (short)localDate.DayOfWeek;
            var dayStartUtc = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var windowStartUtc = dayStartUtc.AddDays(-1);
            var windowEndUtc = dayStartUtc.AddDays(2);

            var workingHours = await db.WorkingHours
                .AsNoTracking()
                .Where(w => w.ProviderId == input.ProviderId && w.DayOfWeek == dayOfWeek)
                .OrderBy(w => w.StartTime)
                .ToListAsync(ct);

            var blockedSlots = await db.BlockedTimeSlots
                .AsNoTracking()
                .Where(b =>
                    b.StartUtc < windowEndUtc
                    && b.EndUtc > windowStartUtc
                    && (b.ProviderId == null || b.ProviderId == input.ProviderId))
                .OrderBy(b => b.StartUtc)
                .Select(b => new BlockedTimeSlot
                {
                    Id = b.Id,
                    ProviderId = b.ProviderId,
                    StartUtc = b.StartUtc,
                    EndUtc = b.EndUtc
                })
                .ToListAsync(ct);

            foreach (var block in blockedSlots)
            {
                block.StartUtc = EnsureUtc(block.StartUtc);
                block.EndUtc = EnsureUtc(block.EndUtc);
            }

            // Pass empty ExistingAppointments so working hours, blocks, lead time, and horizon
            // return 422 slot-unavailable while active overlaps reach EX_Appointments_Provider_NoOverlap (23P01).
            var validatedSlot = slotEngine.ValidateSlot(new SlotValidationRequest(
                input.ProviderId,
                input.StartUtc,
                service.DurationMinutes,
                service.BufferMinutes,
                input.BusinessTimeZone,
                SlotQueryMode.Public,
                workingHours,
                [],
                blockedSlots));

            var trimmedEmail = string.IsNullOrWhiteSpace(input.CustomerEmail)
                ? null
                : input.CustomerEmail.Trim();

            var customer = await db.Customers
                .SingleOrDefaultAsync(c => c.PhoneNormalized == input.CustomerPhoneNormalized, ct);

            if (customer is null)
            {
                customer = new Customer
                {
                    Id = EntityId.New(),
                    FullName = input.CustomerFullName,
                    PhoneNormalized = input.CustomerPhoneNormalized,
                    Email = trimmedEmail,
                    PreferredLocale = input.CustomerPreferredLocale,
                    NoShowCount = 0,
                    CreatedAtUtc = input.NowUtc,
                    UpdatedAtUtc = input.NowUtc
                };
                db.Customers.Add(customer);
            }
            else
            {
                // Preserve existing FullName and only backfill Email when null (FR-012).
                if (customer.Email is null && trimmedEmail is not null)
                {
                    customer.Email = trimmedEmail;
                }

                customer.PreferredLocale = input.CustomerPreferredLocale;
                customer.UpdatedAtUtc = input.NowUtc;
            }

            var appointment = Appointment.CreatePublic(
                EntityId.New(),
                input.ReferenceCode,
                customer.Id,
                input.ProviderId,
                input.ServiceId,
                validatedSlot.StartUtc,
                service.DurationMinutes,
                service.BufferMinutes,
                service.Price,
                input.NowUtc);

            db.Appointments.Add(appointment);

            var renderContext = new TemplateRenderContext(
                input.Settings.NameAr,
                input.Settings.NameEn,
                input.Settings.PrimaryColor,
                input.Settings.TimeZoneId,
                input.Settings.Currency,
                input.Settings.TerminologyPreset,
                customer.FullName,
                customer.PhoneNormalized,
                provider.NameAr,
                provider.NameEn,
                service.NameAr,
                service.NameEn,
                appointment.ReferenceCode,
                appointment.StartUtc,
                appointment.EndUtc,
                appointment.PriceSnapshot,
                input.ManageUrl);

            var emailNotificationId = AddNotificationLogs(
                NotificationTemplateKey.BookingCreated,
                appointment.Id,
                customer.Id,
                customer.PreferredLocale,
                customer.PhoneNormalized,
                customer.Email,
                renderContext,
                input.NowUtc);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new PublicBookingCommitResult(
                appointment.ReferenceCode,
                appointment.Status,
                appointment.StartUtc,
                appointment.EndUtc,
                service.NameAr,
                service.NameEn,
                provider.NameAr,
                provider.NameEn,
                appointment.PriceSnapshot,
                emailNotificationId);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw translated;
        }
    }

    public async Task<PublicBookingLookupRecord?> FindForLookupAsync(
        string normalizedReferenceCode,
        CancellationToken ct = default)
    {
        var record = await (
            from a in db.Appointments.AsNoTracking()
            join s in db.Services.AsNoTracking() on a.ServiceId equals s.Id
            join p in db.Providers.AsNoTracking() on a.ProviderId equals p.Id
            join c in db.Customers.AsNoTracking() on a.CustomerId equals c.Id
            where a.ReferenceCode == normalizedReferenceCode
            select new PublicBookingLookupRecord(
                a.ReferenceCode,
                a.Status,
                a.StartUtc,
                a.EndUtc,
                s.NameAr,
                s.NameEn,
                p.NameAr,
                p.NameEn,
                a.PriceSnapshot,
                c.PhoneNormalized))
            .SingleOrDefaultAsync(ct);

        return record is null
            ? null
            : record with
            {
                StartUtc = EnsureUtc(record.StartUtc),
                EndUtc = EnsureUtc(record.EndUtc)
            };
    }

    public async Task<PublicCancelCommitResult?> CancelPublicBookingAsync(
        PublicCancelCommand command,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        try
        {
            var appointment = await db.Appointments
                .SingleOrDefaultAsync(a => a.ReferenceCode == command.NormalizedReferenceCode, ct);

            if (appointment is null)
            {
                return null;
            }

            var metadata = await (
                from c in db.Customers.AsNoTracking()
                join s in db.Services.AsNoTracking() on appointment.ServiceId equals s.Id
                join p in db.Providers.AsNoTracking() on appointment.ProviderId equals p.Id
                where c.Id == appointment.CustomerId
                select new
                {
                    c.Id,
                    c.FullName,
                    c.PhoneNormalized,
                    c.Email,
                    c.PreferredLocale,
                    ServiceNameAr = s.NameAr,
                    ServiceNameEn = s.NameEn,
                    ProviderNameAr = p.NameAr,
                    ProviderNameEn = p.NameEn
                })
                .SingleAsync(ct);

            if (!string.Equals(
                    PhoneNormalizer.ExtractLast4(metadata.PhoneNormalized),
                    command.PhoneLast4,
                    StringComparison.Ordinal))
            {
                return null;
            }

            var settingsEntity = MapSettings(command.Settings);
            appointment.TransitionTo(
                AppointmentStatus.Cancelled,
                new AppointmentActor(AppointmentActorRole.Public),
                command.NowUtc,
                settingsEntity,
                options.Value.NoShowGraceMinutes,
                command.Reason);

            var renderContext = new TemplateRenderContext(
                command.Settings.NameAr,
                command.Settings.NameEn,
                command.Settings.PrimaryColor,
                command.Settings.TimeZoneId,
                command.Settings.Currency,
                command.Settings.TerminologyPreset,
                metadata.FullName,
                metadata.PhoneNormalized,
                metadata.ProviderNameAr,
                metadata.ProviderNameEn,
                metadata.ServiceNameAr,
                metadata.ServiceNameEn,
                appointment.ReferenceCode,
                EnsureUtc(appointment.StartUtc),
                EnsureUtc(appointment.EndUtc),
                appointment.PriceSnapshot,
                command.ManageUrl,
                appointment.CancellationReason);

            var emailNotificationId = AddNotificationLogs(
                NotificationTemplateKey.BookingCancelled,
                appointment.Id,
                metadata.Id,
                metadata.PreferredLocale,
                metadata.PhoneNormalized,
                metadata.Email,
                renderContext,
                command.NowUtc);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new PublicCancelCommitResult(
                appointment.ReferenceCode,
                appointment.Status,
                appointment.CancelledAtUtc!.Value,
                emailNotificationId);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw translated;
        }
    }

    private Guid? AddNotificationLogs(
        NotificationTemplateKey templateKey,
        Guid appointmentId,
        Guid customerId,
        string locale,
        string phoneNormalized,
        string? email,
        TemplateRenderContext renderContext,
        DateTime nowUtc)
    {
        var renderedWhatsApp = templateRenderer.RenderWhatsApp(templateKey, locale, renderContext);
        db.NotificationLogs.Add(new NotificationLog
        {
            Id = EntityId.New(),
            AppointmentId = appointmentId,
            CustomerId = customerId,
            Channel = NotificationChannel.WhatsAppLink,
            TemplateKey = templateKey,
            Locale = locale,
            Recipient = phoneNormalized,
            Subject = null,
            Body = renderedWhatsApp.WhatsAppUrl,
            Status = NotificationStatus.Generated,
            AttemptCount = 0,
            NextAttemptAtUtc = null,
            CreatedAtUtc = nowUtc
        });

        if (string.IsNullOrEmpty(email))
        {
            return null;
        }

        var renderedEmail = templateRenderer.RenderEmail(templateKey, locale, renderContext);
        var emailLog = new NotificationLog
        {
            Id = EntityId.New(),
            AppointmentId = appointmentId,
            CustomerId = customerId,
            Channel = NotificationChannel.Email,
            TemplateKey = templateKey,
            Locale = locale,
            Recipient = email,
            Subject = renderedEmail.Subject,
            Body = renderedEmail.HtmlBody,
            Status = NotificationStatus.Pending,
            AttemptCount = 0,
            NextAttemptAtUtc = nowUtc,
            CreatedAtUtc = nowUtc
        };
        db.NotificationLogs.Add(emailLog);
        return emailLog.Id;
    }

    private static BusinessSettings MapSettings(BusinessSettingsSnapshot snapshot) =>
        new()
        {
            NameAr = snapshot.NameAr,
            NameEn = snapshot.NameEn,
            LogoUrl = snapshot.LogoUrl,
            PrimaryColor = snapshot.PrimaryColor,
            TimeZoneId = snapshot.TimeZoneId,
            DefaultLocale = snapshot.DefaultLocale,
            Currency = snapshot.Currency,
            WhatsAppNumber = snapshot.WhatsAppNumber,
            CancellationCutoffHours = snapshot.CancellationCutoffHours,
            TerminologyPreset = snapshot.TerminologyPreset,
            RowVersion = snapshot.RowVersion,
            UpdatedAtUtc = snapshot.UpdatedAtUtc
        };

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
