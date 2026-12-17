using System.Text;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Customers;
using MawidFlow.Infrastructure.Appointments;
using MawidFlow.Infrastructure.Notifications;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Customers;

/// <summary>
/// EF Core implementation of <see cref="ICustomerStore"/> providing paginated customer directory search,
/// chronological appointment history, and immutable-phone profile updates (<c>FR-042</c>).
/// </summary>
public sealed class EfCustomerStore(AppDbContext db) : ICustomerStore
{
    public async Task<CustomerListResponse> ListAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = db.Customers.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmed = search.Trim();
            var pattern = $"%{SearchFilterHelper.EscapeLikePattern(trimmed)}%";
            var (phoneSuffix, altPhoneSuffix) = SearchFilterHelper.TryExtractPhoneSuffixes(trimmed);

            if (phoneSuffix is not null && altPhoneSuffix is not null)
            {
                query = query.Where(c =>
                    EF.Functions.ILike(c.FullName, pattern, "\\")
                    || c.PhoneNormalized.EndsWith(phoneSuffix)
                    || c.PhoneNormalized.EndsWith(altPhoneSuffix));
            }
            else if (phoneSuffix is not null)
            {
                query = query.Where(c =>
                    EF.Functions.ILike(c.FullName, pattern, "\\")
                    || c.PhoneNormalized.EndsWith(phoneSuffix));
            }
            else
            {
                query = query.Where(c => EF.Functions.ILike(c.FullName, pattern, "\\"));
            }
        }

        var total = await query.CountAsync(ct);
        if (total == 0)
        {
            return new CustomerListResponse([], page, pageSize, 0);
        }

        var items = await query
            .OrderBy(c => c.FullName)
            .ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new CustomerListItemDto(
                c.Id,
                c.FullName,
                c.PhoneNormalized,
                c.Email,
                c.PreferredLocale,
                c.NoShowCount))
            .ToListAsync(ct);

        return new CustomerListResponse(items, page, pageSize, total);
    }

    public async Task<CustomerDetailRecord?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var customer = await db.Customers
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new
            {
                c.Id,
                c.FullName,
                c.PhoneNormalized,
                c.Email,
                c.PreferredLocale,
                c.NoShowCount,
                c.CreatedAtUtc,
                c.UpdatedAtUtc
            })
            .SingleOrDefaultAsync(ct);

        if (customer is null)
        {
            return null;
        }

        var appointments = await (
            from a in db.Appointments.AsNoTracking()
            join s in db.Services.AsNoTracking() on a.ServiceId equals s.Id
            join p in db.Providers.AsNoTracking() on a.ProviderId equals p.Id
            where a.CustomerId == id
            orderby a.StartUtc descending, a.Id descending
            select new AppointmentSummaryRecord(
                a.Id,
                a.ReferenceCode,
                a.Status,
                a.PaymentStatus,
                a.StartUtc,
                a.EndUtc,
                s.Id,
                s.NameAr,
                s.NameEn,
                p.Id,
                p.NameAr,
                p.NameEn,
                customer.Id,
                customer.FullName,
                customer.PhoneNormalized,
                customer.NoShowCount,
                a.PriceSnapshot,
                a.RowVersion))
            .ToListAsync(ct);

        EfStaffAppointmentStore.NormalizeSummariesUtc(appointments);

        return new CustomerDetailRecord(
            customer.Id,
            customer.FullName,
            customer.PhoneNormalized,
            customer.Email,
            customer.PreferredLocale,
            customer.NoShowCount,
            NotificationLogBuilder.EnsureUtc(customer.CreatedAtUtc),
            NotificationLogBuilder.EnsureUtc(customer.UpdatedAtUtc),
            appointments);
    }

    public async Task<CustomerDto?> UpdateAsync(
        Guid id,
        UpdateCustomerRequest request,
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null)
        {
            return null;
        }

        // PhoneNormalized is immutable per FR-042.
        customer.FullName = request.FullName.Trim();
        customer.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        customer.PreferredLocale = request.PreferredLocale;
        customer.UpdatedAtUtc = NotificationLogBuilder.EnsureUtc(nowUtc);

        await db.SaveChangesAsync(ct);

        return new CustomerDto(
            customer.Id,
            customer.FullName,
            customer.PhoneNormalized,
            customer.Email,
            customer.PreferredLocale,
            customer.NoShowCount,
            NotificationLogBuilder.EnsureUtc(customer.CreatedAtUtc),
            NotificationLogBuilder.EnsureUtc(customer.UpdatedAtUtc));
    }
}

internal static class SearchFilterHelper
{
    public static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    public static (string? PrimarySuffix, string? WithoutLeadingZeroSuffix) TryExtractPhoneSuffixes(string search)
    {
        var sb = new StringBuilder(search.Length);
        var hasDigit = false;
        foreach (var ch in search)
        {
            if (ch is >= '0' and <= '9')
            {
                sb.Append(ch);
                hasDigit = true;
            }
            else if (ch == '+' && sb.Length == 0)
            {
                sb.Append(ch);
            }
            else if (ch is ' ' or '-' or '(' or ')')
            {
                continue;
            }
            else
            {
                return (null, null);
            }
        }

        if (!hasDigit)
        {
            return (null, null);
        }

        var primary = sb.ToString();
        var alt = primary.Length >= 8 && primary[0] == '0' ? primary[1..] : null;
        return (primary, alt);
    }
}
