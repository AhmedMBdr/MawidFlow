using System.Globalization;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Appointments;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Appointments;

/// <summary>
/// Orchestrates staff dashboard KPIs, role-scoped appointment queries, walk-ins,
/// rescheduling, state transitions, clinical notes, and manual payment updates.
/// </summary>
public sealed class StaffAppointmentService(
    IStaffAppointmentStore appointmentStore,
    IAlternativeSlotFinder alternativeSlotFinder,
    IBusinessSettingsService settingsService,
    ITimeZoneValidator timeZoneValidator,
    IReferenceCodeGenerator referenceCodeGenerator,
    INotificationQueue notificationQueue,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    MawidFlowOptions options) : IStaffAppointmentService
{
    private const int MaxReferenceCodeAttempts = 5;
    private static readonly TimeSpan MaxListRange = TimeSpan.FromDays(31);

    public async Task<TodayDashboardResponse> GetTodayDashboardAsync(CancellationToken ct = default)
    {
        var (role, scopedProviderId) = ResolveCallerScope();
        var settings = await settingsService.GetCurrentAsync(ct);
        var businessTimeZone = timeZoneValidator.ResolveOrThrow(settings.TimeZoneId);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        var todayLocal = BusinessTimeConverter.ToBusinessLocalDate(nowUtc, businessTimeZone);
        var todayStartUtc = BusinessTimeConverter.ConvertLocalToUtc(todayLocal, TimeOnly.MinValue, businessTimeZone);
        var tomorrowStartUtc = BusinessTimeConverter.ConvertLocalToUtc(todayLocal.AddDays(1), TimeOnly.MinValue, businessTimeZone);
        var weekStartUtc = BusinessTimeConverter.ConvertLocalToUtc(todayLocal.AddDays(-6), TimeOnly.MinValue, businessTimeZone);
        var thirtyDaysStartUtc = BusinessTimeConverter.ConvertLocalToUtc(todayLocal.AddDays(-29), TimeOnly.MinValue, businessTimeZone);

        var includeRevenueWeek = string.Equals(role, StaffRoles.Admin, StringComparison.Ordinal);

        var data = await appointmentStore.GetTodayDashboardAsync(
            todayStartUtc,
            tomorrowStartUtc,
            thirtyDaysStartUtc,
            weekStartUtc,
            scopedProviderId,
            includeRevenueWeek,
            ct);

        var queue = ProjectSummaries(data.Queue, role);
        var kpis = StaffAppointmentProjector.ProjectDashboardKpis(
            data.Queue,
            data.Completed30d,
            data.NoShow30d,
            data.RevenueWeek,
            role);

        return new TodayDashboardResponse(
            todayLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            settings.TimeZoneId,
            queue,
            kpis);
    }

    public async Task<AppointmentListResponse> ListAsync(
        AdminAppointmentListQuery query,
        CancellationToken ct = default)
    {
        var (role, scopedProviderId) = ResolveCallerScope();
        var errors = new Dictionary<string, string[]>();

        DateTime? normalizedFrom = null;
        if (!query.FromUtc.HasValue)
        {
            errors["fromUtc"] = ["REQUIRED"];
        }
        else if (!TryNormalizeUtc(query.FromUtc.Value, out var fromUtc))
        {
            errors["fromUtc"] = ["TIMEZONE_REQUIRED"];
        }
        else
        {
            normalizedFrom = fromUtc;
        }

        DateTime? normalizedTo = null;
        if (!query.ToUtc.HasValue)
        {
            errors["toUtc"] = ["REQUIRED"];
        }
        else if (!TryNormalizeUtc(query.ToUtc.Value, out var toUtc))
        {
            errors["toUtc"] = ["TIMEZONE_REQUIRED"];
        }
        else
        {
            normalizedTo = toUtc;
        }

        if (normalizedFrom.HasValue && normalizedTo.HasValue)
        {
            if (normalizedTo.Value < normalizedFrom.Value)
            {
                errors["toUtc"] = ["END_BEFORE_START"];
            }
            else if (normalizedTo.Value - normalizedFrom.Value > MaxListRange)
            {
                errors["toUtc"] = ["RANGE_MAX_31_DAYS"];
            }
        }

        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
        {
            errors["status"] = ["STATUS_INVALID"];
        }

        if (query.Page < 1)
        {
            errors["page"] = ["PAGE_INVALID"];
        }

        if (query.PageSize is < 1 or > 100)
        {
            errors["pageSize"] = ["RANGE_1_100"];
        }

        if (query.Search is { Length: > 100 })
        {
            errors["search"] = ["LENGTH_MAX_100"];
        }

        if (errors.Count > 0)
        {
            throw new DomainException(DomainErrors.ValidationFailed(errors));
        }

        var normalizedQuery = query with
        {
            FromUtc = normalizedFrom,
            ToUtc = normalizedTo,
            ProviderId = scopedProviderId ?? query.ProviderId,
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim()
        };

        var data = await appointmentStore.ListAsync(normalizedQuery, scopedProviderId, ct);
        var items = ProjectSummaries(data.Items, role);

        return new AppointmentListResponse(items, query.Page, query.PageSize, data.Total);
    }

    public async Task<AppointmentDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var (role, scopedProviderId) = ResolveCallerScope();
        var record = await appointmentStore.GetByIdAsync(id, scopedProviderId, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        return StaffAppointmentProjector.ProjectDetail(record, role);
    }

    public async Task<AppointmentDto> CreateWalkInAsync(
        CreateWalkInAppointmentRequest request,
        CancellationToken ct = default)
    {
        var (role, createdByUserId) = RequireDeskCaller();
        var startUtc = NormalizeBookingStartUtc(request.StartUtc);

        if (request.CustomerId.HasValue == (request.Customer is not null))
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["customer"] = ["EXACTLY_ONE_CUSTOMER_SOURCE_REQUIRED"] }));
        }

        string? customerFullName = null;
        string? customerPhoneNormalized = null;
        string? customerEmail = null;
        string? customerPreferredLocale = null;

        if (request.Customer is not null)
        {
            customerFullName = request.Customer.FullName.Trim();
            customerPhoneNormalized = PhoneNormalizer.Normalize(
                request.Customer.PhoneCountryCode,
                request.Customer.PhoneNational);
            customerEmail = string.IsNullOrWhiteSpace(request.Customer.Email)
                ? null
                : request.Customer.Email.Trim();
            customerPreferredLocale = request.Customer.PreferredLocale;
        }

        var settings = await settingsService.GetCurrentAsync(ct);
        var businessTimeZone = timeZoneValidator.ResolveOrThrow(settings.TimeZoneId);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        var refCodeAttempts = 0;
        var customerCollisionRetried = false;
        string? referenceCode = null;
        WalkInCommitResult commitResult;

        while (true)
        {
            referenceCode ??= referenceCodeGenerator.Generate(nowUtc, businessTimeZone);
            var manageUrl = BuildManageUrl(options.PublicBaseUrl, referenceCode);

            try
            {
                commitResult = await appointmentStore.CreateWalkInAttemptAsync(
                    new WalkInAttemptInput(
                        request.ServiceId,
                        request.ProviderId,
                        startUtc,
                        referenceCode,
                        request.CustomerId,
                        customerFullName,
                        customerPhoneNormalized,
                        customerEmail,
                        customerPreferredLocale,
                        createdByUserId,
                        settings,
                        businessTimeZone,
                        manageUrl,
                        nowUtc),
                    ct);
                break;
            }
            catch (ReferenceCodeCollisionException ex)
            {
                refCodeAttempts++;
                if (refCodeAttempts >= MaxReferenceCodeAttempts)
                {
                    throw new InvalidOperationException(
                        $"Failed to allocate a unique booking reference code after {MaxReferenceCodeAttempts} attempts.",
                        ex);
                }

                referenceCode = null;
            }
            catch (CustomerPhoneCollisionException)
            {
                if (customerCollisionRetried)
                {
                    throw new ConcurrencyConflictException();
                }

                customerCollisionRetried = true;
            }
            catch (SlotConflictException)
            {
                var alternatives = await alternativeSlotFinder.FindAlternativesAsync(
                    request.ServiceId,
                    request.ProviderId,
                    startUtc,
                    businessTimeZone,
                    SlotQueryMode.Staff,
                    excludeAppointmentId: null,
                    ct: ct);

                throw new DomainException(DomainErrors.SlotConflict(alternatives));
            }
        }

        if (commitResult.EmailNotificationId.HasValue)
        {
            await notificationQueue.EnqueueAsync(commitResult.EmailNotificationId.Value, ct);
        }

        return StaffAppointmentProjector.ProjectDetail(commitResult.Appointment, role);
    }

    public async Task<AppointmentDto> RescheduleAsync(
        Guid id,
        RescheduleAppointmentRequest request,
        CancellationToken ct = default)
    {
        var role = RequireDeskRole();
        var startUtc = NormalizeBookingStartUtc(request.StartUtc);
        var settings = await settingsService.GetCurrentAsync(ct);
        var businessTimeZone = timeZoneValidator.ResolveOrThrow(settings.TimeZoneId);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        RescheduleCommitResult commitResult;
        try
        {
            commitResult = await appointmentStore.RescheduleAsync(
                new RescheduleAppointmentCommand(
                    id,
                    request.ProviderId,
                    startUtc,
                    request.RowVersion,
                    settings,
                    businessTimeZone,
                    options.PublicBaseUrl,
                    nowUtc),
                ct);
        }
        catch (SlotConflictException)
        {
            var serviceId = await appointmentStore.FindAppointmentServiceIdAsync(id, ct);
            IReadOnlyList<SlotAlternative> alternatives = serviceId.HasValue
                ? await alternativeSlotFinder.FindAlternativesAsync(
                    serviceId.Value,
                    request.ProviderId,
                    startUtc,
                    businessTimeZone,
                    SlotQueryMode.Staff,
                    excludeAppointmentId: id,
                    allowInactiveService: true,
                    ct: ct)
                : [];

            throw new DomainException(DomainErrors.SlotConflict(alternatives));
        }

        if (commitResult.EmailNotificationId.HasValue)
        {
            await notificationQueue.EnqueueAsync(commitResult.EmailNotificationId.Value, ct);
        }

        return StaffAppointmentProjector.ProjectDetail(commitResult.Appointment, role);
    }

    public async Task<AppointmentDto> TransitionAsync(
        Guid id,
        TransitionAppointmentRequest request,
        CancellationToken ct = default)
    {
        var (role, scopedProviderId) = ResolveCallerScope();
        var actor = role switch
        {
            StaffRoles.Admin => new AppointmentActor(AppointmentActorRole.Admin),
            StaffRoles.Receptionist => new AppointmentActor(AppointmentActorRole.Receptionist),
            StaffRoles.Provider => new AppointmentActor(AppointmentActorRole.Provider, scopedProviderId),
            _ => throw new DomainException(DomainErrors.Forbidden())
        };

        var settings = await settingsService.GetCurrentAsync(ct);
        var businessTimeZone = timeZoneValidator.ResolveOrThrow(settings.TimeZoneId);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var normalizedReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

        var commitResult = await appointmentStore.TransitionAsync(
            new TransitionAppointmentCommand(
                id,
                request.TargetStatus,
                normalizedReason,
                request.RowVersion,
                actor,
                settings,
                businessTimeZone,
                options.PublicBaseUrl,
                options.NoShowGraceMinutes,
                nowUtc),
            ct);

        if (commitResult.EmailNotificationId.HasValue)
        {
            await notificationQueue.EnqueueAsync(commitResult.EmailNotificationId.Value, ct);
        }

        return StaffAppointmentProjector.ProjectDetail(commitResult.Appointment, role);
    }

    public async Task<AppointmentDto> UpdateNotesAsync(
        Guid id,
        UpdateAppointmentNotesRequest request,
        CancellationToken ct = default)
    {
        var (role, scopedProviderId) = ResolveCallerScope();
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var normalizedNotes = string.IsNullOrEmpty(request.InternalNotes) ? null : request.InternalNotes;

        var updated = await appointmentStore.UpdateNotesAsync(
            new UpdateAppointmentNotesCommand(id, normalizedNotes, request.RowVersion, scopedProviderId, nowUtc),
            ct);

        return StaffAppointmentProjector.ProjectDetail(updated, role);
    }

    public async Task<AppointmentDto> UpdatePaymentAsync(
        Guid id,
        UpdateAppointmentPaymentRequest request,
        CancellationToken ct = default)
    {
        var role = RequireDeskRole();

        if (!Enum.IsDefined(request.PaymentStatus))
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["paymentStatus"] = ["ENUM_INVALID"] }));
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        var updated = await appointmentStore.UpdatePaymentAsync(
            new UpdateAppointmentPaymentCommand(id, request.PaymentStatus, request.RowVersion, nowUtc),
            ct);

        return StaffAppointmentProjector.ProjectDetail(updated, role);
    }

    private (string Role, Guid? ScopedProviderId) ResolveCallerScope()
    {
        var role = currentUser.Role;
        if (string.IsNullOrEmpty(role) || !StaffRoles.All.Contains(role))
        {
            throw new DomainException(DomainErrors.Forbidden());
        }

        Guid? scopedProviderId = role == StaffRoles.Provider
            ? currentUser.ProviderId ?? throw new DomainException(DomainErrors.Forbidden())
            : null;

        return (role, scopedProviderId);
    }

    private string RequireDeskRole()
    {
        var (role, _) = ResolveCallerScope();
        if (role is not (StaffRoles.Admin or StaffRoles.Receptionist))
        {
            throw new DomainException(DomainErrors.Forbidden());
        }

        return role;
    }

    private (string Role, Guid UserId) RequireDeskCaller()
    {
        var role = RequireDeskRole();
        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            throw new DomainException(DomainErrors.Forbidden());
        }

        return (role, userId);
    }

    private static AppointmentSummaryDto[] ProjectSummaries(
        IReadOnlyList<AppointmentSummaryRecord> records,
        string role)
    {
        var items = new AppointmentSummaryDto[records.Count];
        for (var i = 0; i < records.Count; i++)
        {
            items[i] = StaffAppointmentProjector.ProjectSummary(records[i], role);
        }

        return items;
    }

    private static bool TryNormalizeUtc(DateTime value, out DateTime utcValue)
    {
        switch (value.Kind)
        {
            case DateTimeKind.Utc:
                utcValue = value;
                return true;
            case DateTimeKind.Local:
                utcValue = value.ToUniversalTime();
                return true;
            default:
                utcValue = default;
                return false;
        }
    }

    private static DateTime NormalizeBookingStartUtc(DateTime startUtc) =>
        TryNormalizeUtc(startUtc, out var normalized)
            ? normalized
            : throw new DomainException(DomainErrors.SlotUnavailable("Start time must specify a UTC or local timezone kind."));

    private static string BuildManageUrl(string publicBaseUrl, string referenceCode) =>
        string.IsNullOrWhiteSpace(publicBaseUrl)
            ? $"/manage/{referenceCode}"
            : $"{publicBaseUrl.TrimEnd('/')}/manage/{referenceCode}";
}
