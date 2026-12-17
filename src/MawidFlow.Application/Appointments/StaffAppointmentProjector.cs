using MawidFlow.Application.Identity;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Appointments;

/// <summary>
/// Projects unmasked persistence records into role-scoped DTOs per SRS §2.3 and FR-036.
/// </summary>
public static class StaffAppointmentProjector
{
    public static AppointmentSummaryDto ProjectSummary(AppointmentSummaryRecord record, string role)
    {
        var canSeePriceAndPhone = IsDeskOrAdmin(role);

        return new AppointmentSummaryDto(
            record.Id,
            record.ReferenceCode,
            record.Status,
            record.PaymentStatus,
            record.StartUtc,
            record.EndUtc,
            record.ServiceId,
            record.ServiceNameAr,
            record.ServiceNameEn,
            record.ProviderId,
            record.ProviderNameAr,
            record.ProviderNameEn,
            record.CustomerId,
            record.CustomerFullName,
            canSeePriceAndPhone ? record.CustomerPhoneNormalized : ContactMasker.MaskPhone(record.CustomerPhoneNormalized),
            record.CustomerNoShowCount,
            canSeePriceAndPhone ? record.PriceSnapshot : null,
            record.RowVersion);
    }

    public static AppointmentDto ProjectDetail(AppointmentDetailRecord record, string role)
    {
        var canSeePriceAndContact = IsDeskOrAdmin(role);

        return new AppointmentDto(
            record.Id,
            record.ReferenceCode,
            record.Status,
            record.PaymentStatus,
            record.StartUtc,
            record.EndUtc,
            record.BufferEndUtc,
            new AppointmentServiceSummaryDto(
                record.ServiceId,
                record.ServiceNameAr,
                record.ServiceNameEn,
                record.ServiceDurationMinutes,
                record.ServiceBufferMinutes),
            new AppointmentProviderSummaryDto(
                record.ProviderId,
                record.ProviderNameAr,
                record.ProviderNameEn),
            new AppointmentCustomerDto(
                record.CustomerId,
                record.CustomerFullName,
                canSeePriceAndContact ? record.CustomerPhoneNormalized : ContactMasker.MaskPhone(record.CustomerPhoneNormalized),
                canSeePriceAndContact ? record.CustomerEmail : null,
                record.CustomerNoShowCount),
            canSeePriceAndContact ? record.PriceSnapshot : null,
            record.InternalNotes,
            record.CancellationReason,
            record.CancelledAtUtc,
            record.CreatedAtUtc,
            record.UpdatedAtUtc,
            record.RowVersion);
    }

    public static DashboardKpisDto ProjectDashboardKpis(
        IReadOnlyList<AppointmentSummaryRecord> todayQueue,
        int completed30d,
        int noShow30d,
        decimal? revenueWeek,
        string role)
    {
        var byStatus = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var statusName in Enum.GetNames<AppointmentStatus>())
        {
            byStatus[statusName] = 0;
        }

        foreach (var item in todayQueue)
        {
            var key = item.Status.ToString();
            byStatus[key] = byStatus.TryGetValue(key, out var count) ? count + 1 : 1;
        }

        var denominator = completed30d + noShow30d;
        var noShowRate30d = denominator == 0
            ? 0m
            : Math.Round((decimal)noShow30d / denominator, 4, MidpointRounding.AwayFromZero);

        var isAdmin = string.Equals(role, StaffRoles.Admin, StringComparison.Ordinal);
        decimal? revenueToday = isAdmin
            ? todayQueue
                .Where(a => a.Status is not AppointmentStatus.Cancelled and not AppointmentStatus.NoShow)
                .Sum(a => a.PriceSnapshot)
            : null;
        decimal? projectedRevenueWeek = isAdmin ? (revenueWeek ?? 0m) : null;

        return new DashboardKpisDto(
            todayQueue.Count,
            byStatus,
            noShowRate30d,
            revenueToday,
            projectedRevenueWeek);
    }

    private static bool IsDeskOrAdmin(string role) =>
        string.Equals(role, StaffRoles.Admin, StringComparison.Ordinal)
        || string.Equals(role, StaffRoles.Receptionist, StringComparison.Ordinal);
}
