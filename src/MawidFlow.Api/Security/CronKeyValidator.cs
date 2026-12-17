using System.Security.Cryptography;
using System.Text;
using MawidFlow.Domain.Common;

namespace MawidFlow.Api.Security;

public static class CronKeyValidator
{
    public const string HeaderName = "X-MWF-Cron-Key";

    public static void EnsureValid(HttpContext ctx, string? expectedKey)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (string.IsNullOrEmpty(expectedKey) ||
            !ctx.Request.Headers.TryGetValue(HeaderName, out var providedValues) ||
            providedValues.Count != 1)
        {
            throw new DomainException(DomainErrors.Unauthenticated("Invalid or missing cron key."));
        }

        var provided = providedValues[0];
        if (string.IsNullOrEmpty(provided))
        {
            throw new DomainException(DomainErrors.Unauthenticated("Invalid or missing cron key."));
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expectedKey);
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        if (!CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            throw new DomainException(DomainErrors.Unauthenticated("Invalid or missing cron key."));
        }
    }
}
