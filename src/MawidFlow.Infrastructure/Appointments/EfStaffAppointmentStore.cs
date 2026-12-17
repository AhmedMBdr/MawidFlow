using System.Data;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Notifications;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Appointments;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Customers;
using MawidFlow.Infrastructure.Notifications;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Appointments;

/// <summary>
/// EF Core implementation of <see cref="IStaffAppointmentStore"/> enforcing PostgreSQL exclusion-constraint
/// concurrency, <c>xmin</c> optimistic locking, provider IDOR scoping, and two-query dashboard loading.
/// </summary>
public sealed class EfStaffAppointmentStore(
    AppDbContext db,
    SlotCalculationEngine slotEngine,
    ITemplateRenderer templateRenderer) : IStaffAppointmentStore
{
    public Task<Guid?> FindAppointmentServiceIdAsync(Guid appointmentId, CancellationToken ct = default) =>
        db.Appointments
            .AsNoTracking()
            .Where(a => a.Id == appointmentId)
            .Select(a => (Guid?)a.ServiceId)
            .SingleOrDefaultAsync(ct);

    public async Task<TodayDashboardData> GetTodayDashboardAsync(
        DateTime todayStartUtc,
        DateTime todayEndUtc,
        DateTime trailing30dStartUtc,
        DateTime trailing7dStartUtc,
        Guid? scopedProviderId,
        bool includeRevenueWeek,
        CancellationToken ct = default)
    {
        var utcTodayStart = NotificationLogBuilder.EnsureUtc(todayStartUtc);
        var utcTodayEnd = NotificationLogBuilder.EnsureUtc(todayEndUtc);
        var utc30dStart = NotificationLogBuilder.EnsureUtc(trailing30dStartUtc);
        var utc7dStart = NotificationLogBuilder.EnsureUtc(trailing7dStartUtc);

        // Query 1: today's queue ordered chronologically with stable Id tie-breaker.
        var queueQuery =
            from a in db.Appointments.AsNoTracking()
            join s in db.Services.AsNoTracking() on a.ServiceId equals s.Id
            join p in db.Providers.AsNoTracking() on a.ProviderId equals p.Id
            join c in db.Customers.AsNoTracking() on a.CustomerId equals c.Id
            where a.StartUtc >= utcTodayStart && a.StartUtc < utcTodayEnd
            select new { a, s, p, c };

        if (scopedProviderId.HasValue)
        {
            var pid = scopedProviderId.Value;
            queueQuery = queueQuery.Where(x => x.a.ProviderId == pid);
        }

        var queue = await queueQuery
            .OrderBy(x => x.a.StartUtc)
            .ThenBy(x => x.a.Id)
            .Select(x => new AppointmentSummaryRecord(
                x.a.Id,
                x.a.ReferenceCode,
                x.a.Status,
                x.a.PaymentStatus,
                x.a.StartUtc,
                x.a.EndUtc,
                x.s.Id,
                x.s.NameAr,
                x.s.NameEn,
                x.p.Id,
                x.p.NameAr,
                x.p.NameEn,
                x.c.Id,
                x.c.FullName,
                x.c.PhoneNormalized,
                x.c.NoShowCount,
                x.a.PriceSnapshot,
                x.a.RowVersion))
            .ToListAsync(ct);

        NormalizeSummariesUtc(queue);

        // Query 2: single aggregate query for trailing 30d no-show rate and optional 7d revenue.
        var aggregateBase = db.Appointments
            .AsNoTracking()
            .Where(a => a.StartUtc >= utc30dStart && a.StartUtc < utcTodayEnd);

        if (scopedProviderId.HasValue)
        {
            var pid = scopedProviderId.Value;
            aggregateBase = aggregateBase.Where(a => a.ProviderId == pid);
        }

        if (includeRevenueWeek)
        {
            var stats = await aggregateBase
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Completed30d = g.Count(a => a.Status == AppointmentStatus.Completed),
                    NoShow30d = g.Count(a => a.Status == AppointmentStatus.NoShow),
                    RevenueWeek = g.Where(a =>
                            a.StartUtc >= utc7dStart
                            && a.Status != AppointmentStatus.Cancelled
                            && a.Status != AppointmentStatus.NoShow)
                        .Sum(a => (decimal?)a.PriceSnapshot)
                })
                .SingleOrDefaultAsync(ct);

            return new TodayDashboardData(
                queue,
                stats?.Completed30d ?? 0,
                stats?.NoShow30d ?? 0,
                stats?.RevenueWeek ?? 0m);
        }

        var counts = await aggregateBase
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Completed30d = g.Count(a => a.Status == AppointmentStatus.Completed),
                NoShow30d = g.Count(a => a.Status == AppointmentStatus.NoShow)
            })
            .SingleOrDefaultAsync(ct);

        return new TodayDashboardData(
            queue,
            counts?.Completed30d ?? 0,
            counts?.NoShow30d ?? 0,
            null);
    }

    public async Task<AppointmentListData> ListAsync(
        AdminAppointmentListQuery query,
        Guid? scopedProviderId,
        CancellationToken ct = default)
    {
        var baseQuery =
            from a in db.Appointments.AsNoTracking()
            join s in db.Services.AsNoTracking() on a.ServiceId equals s.Id
            join p in db.Providers.AsNoTracking() on a.ProviderId equals p.Id
            join c in db.Customers.AsNoTracking() on a.CustomerId equals c.Id
            select new { a, s, p, c };

        if (query.FromUtc.HasValue)
        {
            var fromUtc = NotificationLogBuilder.EnsureUtc(query.FromUtc.Value);
            baseQuery = baseQuery.Where(x => x.a.StartUtc >= fromUtc);
        }

        if (query.ToUtc.HasValue)
        {
            var toUtc = NotificationLogBuilder.EnsureUtc(query.ToUtc.Value);
            baseQuery = baseQuery.Where(x => x.a.StartUtc <= toUtc);
        }

        var effectiveProviderId = scopedProviderId ?? query.ProviderId;
        if (effectiveProviderId.HasValue)
        {
            var pid = effectiveProviderId.Value;
            baseQuery = baseQuery.Where(x => x.a.ProviderId == pid);
        }

        if (query.Status.HasValue)
        {
            var status = query.Status.Value;
            baseQuery = baseQuery.Where(x => x.a.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var trimmed = query.Search.Trim();
            var pattern = $"%{SearchFilterHelper.EscapeLikePattern(trimmed)}%";
            var (phoneSuffix, altPhoneSuffix) = SearchFilterHelper.TryExtractPhoneSuffixes(trimmed);

            if (phoneSuffix is not null && altPhoneSuffix is not null)
            {
                baseQuery = baseQuery.Where(x =>
                    EF.Functions.ILike(x.a.ReferenceCode, pattern, "\\")
                    || EF.Functions.ILike(x.c.FullName, pattern, "\\")
                    || x.c.PhoneNormalized.EndsWith(phoneSuffix)
                    || x.c.PhoneNormalized.EndsWith(altPhoneSuffix));
            }
            else if (phoneSuffix is not null)
            {
                baseQuery = baseQuery.Where(x =>
                    EF.Functions.ILike(x.a.ReferenceCode, pattern, "\\")
                    || EF.Functions.ILike(x.c.FullName, pattern, "\\")
                    || x.c.PhoneNormalized.EndsWith(phoneSuffix));
            }
            else
            {
                baseQuery = baseQuery.Where(x =>
                    EF.Functions.ILike(x.a.ReferenceCode, pattern, "\\")
                    || EF.Functions.ILike(x.c.FullName, pattern, "\\"));
            }
        }

        var total = await baseQuery.CountAsync(ct);
        if (total == 0)
        {
            return new AppointmentListData([], 0);
        }

        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize is < 1 or > 100 ? 25 : query.PageSize;

        var items = await baseQuery
            .OrderBy(x => x.a.StartUtc)
            .ThenBy(x => x.a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new AppointmentSummaryRecord(
                x.a.Id,
                x.a.ReferenceCode,
                x.a.Status,
                x.a.PaymentStatus,
                x.a.StartUtc,
                x.a.EndUtc,
                x.s.Id,
                x.s.NameAr,
                x.s.NameEn,
                x.p.Id,
                x.p.NameAr,
                x.p.NameEn,
                x.c.Id,
                x.c.FullName,
                x.c.PhoneNormalized,
                x.c.NoShowCount,
                x.a.PriceSnapshot,
                x.a.RowVersion))
            .ToListAsync(ct);

        NormalizeSummariesUtc(items);
        return new AppointmentListData(items, total);
    }

    public Task<AppointmentDetailRecord?> GetByIdAsync(
        Guid id,
        Guid? scopedProviderId,
        CancellationToken ct = default) =>
        LoadDetailByIdAsync(id, scopedProviderId, ct);

    public async Task<WalkInCommitResult> CreateWalkInAttemptAsync(
        WalkInAttemptInput input,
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

            var startUtc = NotificationLogBuilder.EnsureUtc(input.StartUtc);
            var nowUtc = NotificationLogBuilder.EnsureUtc(input.NowUtc);
            var (workingHours, blockedSlots) = await LoadSchedulingContextAsync(
                input.ProviderId,
                startUtc,
                input.BusinessTimeZone,
                ct);

            // Leave ExistingAppointments empty so active collisions hit EX_Appointments_Provider_NoOverlap (23P01).
            var validatedSlot = slotEngine.ValidateSlot(new SlotValidationRequest(
                input.ProviderId,
                startUtc,
                service.DurationMinutes,
                service.BufferMinutes,
                input.BusinessTimeZone,
                SlotQueryMode.Staff,
                workingHours,
                [],
                blockedSlots));

            Customer customer;
            if (input.CustomerId.HasValue)
            {
                customer = await db.Customers
                    .AsNoTracking()
                    .SingleOrDefaultAsync(c => c.Id == input.CustomerId.Value, ct)
                    ?? throw new DomainException(DomainErrors.NotFound());
            }
            else
            {
                var trimmedEmail = string.IsNullOrWhiteSpace(input.CustomerEmail)
                    ? null
                    : input.CustomerEmail.Trim();

                var existingCustomer = await db.Customers
                    .SingleOrDefaultAsync(c => c.PhoneNormalized == input.CustomerPhoneNormalized, ct);

                if (existingCustomer is null)
                {
                    customer = new Customer
                    {
                        Id = EntityId.New(),
                        FullName = input.CustomerFullName!.Trim(),
                        PhoneNormalized = input.CustomerPhoneNormalized!,
                        Email = trimmedEmail,
                        PreferredLocale = input.CustomerPreferredLocale!,
                        NoShowCount = 0,
                        CreatedAtUtc = nowUtc,
                        UpdatedAtUtc = nowUtc
                    };
                    db.Customers.Add(customer);
                }
                else
                {
                    // Preserve existing FullName and only backfill null Email.
                    if (existingCustomer.Email is null && trimmedEmail is not null)
                    {
                        existingCustomer.Email = trimmedEmail;
                    }

                    if (!string.IsNullOrWhiteSpace(input.CustomerPreferredLocale))
                    {
                        existingCustomer.PreferredLocale = input.CustomerPreferredLocale;
                    }

                    existingCustomer.UpdatedAtUtc = nowUtc;
                    customer = existingCustomer;
                }
            }

            var appointment = Appointment.CreateWalkIn(
                EntityId.New(),
                input.ReferenceCode,
                customer.Id,
                input.ProviderId,
                input.ServiceId,
                validatedSlot.StartUtc,
                service.DurationMinutes,
                service.BufferMinutes,
                service.Price,
                input.CreatedByUserId,
                nowUtc);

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

            var emailNotificationId = NotificationLogBuilder.AddForAppointment(
                db,
                templateRenderer,
                NotificationTemplateKey.BookingConfirmed,
                appointment.Id,
                customer.Id,
                customer.PreferredLocale,
                customer.PhoneNormalized,
                customer.Email,
                renderContext,
                nowUtc);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var detail = new AppointmentDetailRecord(
                appointment.Id,
                appointment.ReferenceCode,
                appointment.Status,
                appointment.PaymentStatus,
                NotificationLogBuilder.EnsureUtc(appointment.StartUtc),
                NotificationLogBuilder.EnsureUtc(appointment.EndUtc),
                NotificationLogBuilder.EnsureUtc(appointment.BufferEndUtc),
                service.Id,
                service.NameAr,
                service.NameEn,
                service.DurationMinutes,
                service.BufferMinutes,
                provider.Id,
                provider.NameAr,
                provider.NameEn,
                customer.Id,
                customer.FullName,
                customer.PhoneNormalized,
                customer.Email,
                customer.NoShowCount,
                appointment.PriceSnapshot,
                appointment.InternalNotes,
                appointment.CancellationReason,
                appointment.CancelledAtUtc.HasValue ? NotificationLogBuilder.EnsureUtc(appointment.CancelledAtUtc.Value) : null,
                NotificationLogBuilder.EnsureUtc(appointment.CreatedAtUtc),
                NotificationLogBuilder.EnsureUtc(appointment.UpdatedAtUtc),
                appointment.RowVersion);

            return new WalkInCommitResult(detail, emailNotificationId);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw translated;
        }
    }

    public async Task<RescheduleCommitResult> RescheduleAsync(
        RescheduleAppointmentCommand command,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        try
        {
            var appointment = await db.Appointments
                .SingleOrDefaultAsync(a => a.Id == command.AppointmentId, ct)
                ?? throw new DomainException(DomainErrors.NotFound());

            BeginOptimisticUpdate(appointment, command.RowVersion);

            if (appointment.Status is not (AppointmentStatus.Pending or AppointmentStatus.Confirmed))
            {
                throw new DomainException(DomainErrors.InvalidTransition(
                    $"Appointments in status '{appointment.Status}' cannot be rescheduled."));
            }

            // FR-039: Rescheduling keeps the appointment's ServiceId even if the service was later deactivated.
            var service = await db.Services
                .AsNoTracking()
                .Where(s => s.Id == appointment.ServiceId)
                .Select(s => new
                {
                    s.Id,
                    s.NameAr,
                    s.NameEn,
                    s.DurationMinutes,
                    s.BufferMinutes
                })
                .SingleOrDefaultAsync(ct)
                ?? throw new DomainException(DomainErrors.NotFound());

            var provider = await db.Providers
                .AsNoTracking()
                .Where(p => p.Id == command.ProviderId)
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
                .AnyAsync(ps => ps.ProviderId == command.ProviderId && ps.ServiceId == appointment.ServiceId, ct);

            if (provider is null || !provider.IsActive || !isLinked)
            {
                throw new DomainException(DomainErrors.ProviderServiceMismatch());
            }

            var requestedStartUtc = NotificationLogBuilder.EnsureUtc(command.StartUtc);
            var nowUtc = NotificationLogBuilder.EnsureUtc(command.NowUtc);
            var (workingHours, blockedSlots) = await LoadSchedulingContextAsync(
                command.ProviderId,
                requestedStartUtc,
                command.BusinessTimeZone,
                ct);

            // Leave ExistingAppointments empty so self-overlap succeeds while other active overlaps hit 23P01.
            var validatedSlot = slotEngine.ValidateSlot(new SlotValidationRequest(
                command.ProviderId,
                requestedStartUtc,
                service.DurationMinutes,
                service.BufferMinutes,
                command.BusinessTimeZone,
                SlotQueryMode.Staff,
                workingHours,
                [],
                blockedSlots,
                ExcludeAppointmentId: appointment.Id));

            var previousStartUtc = NotificationLogBuilder.EnsureUtc(appointment.StartUtc);
            appointment.ProviderId = command.ProviderId;
            appointment.StartUtc = validatedSlot.StartUtc;
            appointment.EndUtc = validatedSlot.StartUtc.AddMinutes(service.DurationMinutes);
            appointment.BufferEndUtc = validatedSlot.StartUtc.AddMinutes(service.DurationMinutes + service.BufferMinutes);
            appointment.UpdatedAtUtc = nowUtc;

            var customer = await db.Customers
                .AsNoTracking()
                .Where(c => c.Id == appointment.CustomerId)
                .Select(c => new
                {
                    c.Id,
                    c.FullName,
                    c.PhoneNormalized,
                    c.Email,
                    c.PreferredLocale,
                    c.NoShowCount
                })
                .SingleAsync(ct);

            var renderContext = new TemplateRenderContext(
                command.Settings.NameAr,
                command.Settings.NameEn,
                command.Settings.PrimaryColor,
                command.Settings.TimeZoneId,
                command.Settings.Currency,
                command.Settings.TerminologyPreset,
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
                NotificationLogBuilder.BuildManageUrl(command.PublicBaseUrl, appointment.ReferenceCode),
                CancellationReason: null,
                PreviousStartUtc: previousStartUtc);

            var emailNotificationId = NotificationLogBuilder.AddForAppointment(
                db,
                templateRenderer,
                NotificationTemplateKey.BookingRescheduled,
                appointment.Id,
                customer.Id,
                customer.PreferredLocale,
                customer.PhoneNormalized,
                customer.Email,
                renderContext,
                nowUtc);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var detail = new AppointmentDetailRecord(
                appointment.Id,
                appointment.ReferenceCode,
                appointment.Status,
                appointment.PaymentStatus,
                NotificationLogBuilder.EnsureUtc(appointment.StartUtc),
                NotificationLogBuilder.EnsureUtc(appointment.EndUtc),
                NotificationLogBuilder.EnsureUtc(appointment.BufferEndUtc),
                service.Id,
                service.NameAr,
                service.NameEn,
                service.DurationMinutes,
                service.BufferMinutes,
                provider.Id,
                provider.NameAr,
                provider.NameEn,
                customer.Id,
                customer.FullName,
                customer.PhoneNormalized,
                customer.Email,
                customer.NoShowCount,
                appointment.PriceSnapshot,
                appointment.InternalNotes,
                appointment.CancellationReason,
                appointment.CancelledAtUtc.HasValue ? NotificationLogBuilder.EnsureUtc(appointment.CancelledAtUtc.Value) : null,
                NotificationLogBuilder.EnsureUtc(appointment.CreatedAtUtc),
                NotificationLogBuilder.EnsureUtc(appointment.UpdatedAtUtc),
                appointment.RowVersion);

            return new RescheduleCommitResult(detail, emailNotificationId);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw translated;
        }
    }

    public async Task<TransitionCommitResult> TransitionAsync(
        TransitionAppointmentCommand command,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        try
        {
            var isProviderScoped = command.Actor.Role == AppointmentActorRole.Provider;
            if (isProviderScoped && !command.Actor.ProviderId.HasValue)
            {
                throw new DomainException(DomainErrors.NotFound());
            }

            var appointmentQuery = db.Appointments.Where(a => a.Id == command.AppointmentId);
            if (isProviderScoped)
            {
                var pid = command.Actor.ProviderId!.Value;
                appointmentQuery = appointmentQuery.Where(a => a.ProviderId == pid);
            }

            // IDOR & existence check BEFORE any RowVersion check or domain transition.
            var appointment = await appointmentQuery.SingleOrDefaultAsync(ct)
                ?? throw new DomainException(DomainErrors.NotFound());

            BeginOptimisticUpdate(appointment, command.RowVersion);

            var nowUtc = NotificationLogBuilder.EnsureUtc(command.NowUtc);
            var outcome = appointment.TransitionTo(
                command.TargetStatus,
                command.Actor,
                nowUtc,
                NotificationLogBuilder.MapSettings(command.Settings),
                command.NoShowGraceMinutes,
                command.Reason);

            Guid? emailNotificationId = null;
            if (outcome.NotificationTemplate is { } templateKey)
            {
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
                    NotificationLogBuilder.EnsureUtc(appointment.StartUtc),
                    NotificationLogBuilder.EnsureUtc(appointment.EndUtc),
                    appointment.PriceSnapshot,
                    NotificationLogBuilder.BuildManageUrl(command.PublicBaseUrl, appointment.ReferenceCode),
                    appointment.CancellationReason);

                emailNotificationId = NotificationLogBuilder.AddForAppointment(
                    db,
                    templateRenderer,
                    templateKey,
                    appointment.Id,
                    metadata.Id,
                    metadata.PreferredLocale,
                    metadata.PhoneNormalized,
                    metadata.Email,
                    renderContext,
                    nowUtc);
            }

            // Save appointment + notification logs first so xmin concurrency check executes before bulk update.
            await db.SaveChangesAsync(ct);

            if (outcome.IncrementNoShowCount)
            {
                await db.Customers
                    .Where(c => c.Id == appointment.CustomerId)
                    .ExecuteUpdateAsync(
                        s => s
                            .SetProperty(c => c.NoShowCount, c => c.NoShowCount + 1)
                            .SetProperty(c => c.UpdatedAtUtc, nowUtc),
                        ct);
            }

            var detail = (await LoadDetailByIdAsync(appointment.Id, scopedProviderId: null, ct))!;
            await tx.CommitAsync(ct);

            return new TransitionCommitResult(detail, emailNotificationId);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw translated;
        }
    }

    public async Task<AppointmentDetailRecord> UpdateNotesAsync(
        UpdateAppointmentNotesCommand command,
        CancellationToken ct = default)
    {
        var query = db.Appointments.Where(a => a.Id == command.AppointmentId);
        if (command.ScopedProviderId.HasValue)
        {
            var pid = command.ScopedProviderId.Value;
            query = query.Where(a => a.ProviderId == pid);
        }

        var appointment = await query.SingleOrDefaultAsync(ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        BeginOptimisticUpdate(appointment, command.RowVersion);

        appointment.InternalNotes = string.IsNullOrEmpty(command.InternalNotes) ? null : command.InternalNotes;
        appointment.UpdatedAtUtc = NotificationLogBuilder.EnsureUtc(command.NowUtc);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            db.ChangeTracker.Clear();
            throw translated;
        }

        return (await LoadDetailByIdAsync(appointment.Id, command.ScopedProviderId, ct))!;
    }

    public async Task<AppointmentDetailRecord> UpdatePaymentAsync(
        UpdateAppointmentPaymentCommand command,
        CancellationToken ct = default)
    {
        var appointment = await db.Appointments
            .SingleOrDefaultAsync(a => a.Id == command.AppointmentId, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        BeginOptimisticUpdate(appointment, command.RowVersion);

        appointment.PaymentStatus = command.PaymentStatus;
        appointment.UpdatedAtUtc = NotificationLogBuilder.EnsureUtc(command.NowUtc);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            db.ChangeTracker.Clear();
            throw translated;
        }

        return (await LoadDetailByIdAsync(appointment.Id, scopedProviderId: null, ct))!;
    }

    private void BeginOptimisticUpdate(Appointment appointment, uint expectedRowVersion)
    {
        if (appointment.RowVersion != expectedRowVersion)
        {
            throw new ConcurrencyConflictException();
        }

        db.Entry(appointment).Property(a => a.RowVersion).OriginalValue = expectedRowVersion;
        // Force UPDATE even when field values and frozen test clocks match existing values so xmin is verified.
        db.Entry(appointment).Property(a => a.UpdatedAtUtc).IsModified = true;
    }

    private async Task<(IReadOnlyList<WorkingHour> WorkingHours, IReadOnlyList<BlockedTimeSlot> BlockedSlots)> LoadSchedulingContextAsync(
        Guid providerId,
        DateTime startUtc,
        TimeZoneInfo businessTimeZone,
        CancellationToken ct)
    {
        var localDate = BusinessTimeConverter.ToBusinessLocalDate(startUtc, businessTimeZone);
        var dayOfWeek = (short)localDate.DayOfWeek;
        var dayStartUtc = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var windowStartUtc = dayStartUtc.AddDays(-1);
        var windowEndUtc = dayStartUtc.AddDays(2);

        var workingHours = await db.WorkingHours
            .AsNoTracking()
            .Where(w => w.ProviderId == providerId && w.DayOfWeek == dayOfWeek)
            .OrderBy(w => w.StartTime)
            .ToListAsync(ct);

        var blockedSlots = await db.BlockedTimeSlots
            .AsNoTracking()
            .Where(b =>
                b.StartUtc < windowEndUtc
                && b.EndUtc > windowStartUtc
                && (b.ProviderId == null || b.ProviderId == providerId))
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
            block.StartUtc = NotificationLogBuilder.EnsureUtc(block.StartUtc);
            block.EndUtc = NotificationLogBuilder.EnsureUtc(block.EndUtc);
        }

        return (workingHours, blockedSlots);
    }

    private async Task<AppointmentDetailRecord?> LoadDetailByIdAsync(
        Guid id,
        Guid? scopedProviderId,
        CancellationToken ct)
    {
        var query =
            from a in db.Appointments.AsNoTracking()
            join s in db.Services.AsNoTracking() on a.ServiceId equals s.Id
            join p in db.Providers.AsNoTracking() on a.ProviderId equals p.Id
            join c in db.Customers.AsNoTracking() on a.CustomerId equals c.Id
            where a.Id == id
            select new { a, s, p, c };

        if (scopedProviderId.HasValue)
        {
            var pid = scopedProviderId.Value;
            query = query.Where(x => x.a.ProviderId == pid);
        }

        var record = await query
            .Select(x => new AppointmentDetailRecord(
                x.a.Id,
                x.a.ReferenceCode,
                x.a.Status,
                x.a.PaymentStatus,
                x.a.StartUtc,
                x.a.EndUtc,
                x.a.BufferEndUtc,
                x.s.Id,
                x.s.NameAr,
                x.s.NameEn,
                x.s.DurationMinutes,
                x.s.BufferMinutes,
                x.p.Id,
                x.p.NameAr,
                x.p.NameEn,
                x.c.Id,
                x.c.FullName,
                x.c.PhoneNormalized,
                x.c.Email,
                x.c.NoShowCount,
                x.a.PriceSnapshot,
                x.a.InternalNotes,
                x.a.CancellationReason,
                x.a.CancelledAtUtc,
                x.a.CreatedAtUtc,
                x.a.UpdatedAtUtc,
                x.a.RowVersion))
            .SingleOrDefaultAsync(ct);

        if (record is null)
        {
            return null;
        }

        return record with
        {
            StartUtc = NotificationLogBuilder.EnsureUtc(record.StartUtc),
            EndUtc = NotificationLogBuilder.EnsureUtc(record.EndUtc),
            BufferEndUtc = NotificationLogBuilder.EnsureUtc(record.BufferEndUtc),
            CancelledAtUtc = record.CancelledAtUtc.HasValue
                ? NotificationLogBuilder.EnsureUtc(record.CancelledAtUtc.Value)
                : null,
            CreatedAtUtc = NotificationLogBuilder.EnsureUtc(record.CreatedAtUtc),
            UpdatedAtUtc = NotificationLogBuilder.EnsureUtc(record.UpdatedAtUtc)
        };
    }

    internal static void NormalizeSummariesUtc(List<AppointmentSummaryRecord> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.StartUtc.Kind != DateTimeKind.Utc || item.EndUtc.Kind != DateTimeKind.Utc)
            {
                items[i] = item with
                {
                    StartUtc = NotificationLogBuilder.EnsureUtc(item.StartUtc),
                    EndUtc = NotificationLogBuilder.EnsureUtc(item.EndUtc)
                };
            }
        }
    }
}
