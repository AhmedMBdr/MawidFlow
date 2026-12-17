namespace MawidFlow.Infrastructure.Notifications;

public sealed class ResendOptions
{
    public const string SectionName = "Resend";

    public string ApiKey { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.resend.com/";
    public string[] DemoAllowlist { get; set; } = [];

    public bool IsAllowlisted(string? recipient)
    {
        if (string.IsNullOrWhiteSpace(recipient) || DemoAllowlist is null || DemoAllowlist.Length == 0)
        {
            return false;
        }

        var normalizedRecipient = recipient.Trim();
        foreach (var entry in DemoAllowlist)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            var candidates = entry.Split(
                [',', ';'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var candidate in candidates)
            {
                if (string.Equals(candidate, normalizedRecipient, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
