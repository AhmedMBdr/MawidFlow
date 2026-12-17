namespace MawidFlow.Domain.ValueRules;

public static class ContactMasker
{
    public static string MaskPhone(string? phone)
    {
        if (string.IsNullOrEmpty(phone))
        {
            return string.Empty;
        }

        return phone.Length <= 4
            ? "****"
            : $"***{phone[^4..]}";
    }

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrEmpty(email))
        {
            return string.Empty;
        }

        var atIndex = email.IndexOf('@');
        if (atIndex <= 0 || atIndex == email.Length - 1)
        {
            return "***";
        }

        return $"{email[0]}***{email[atIndex..]}";
    }
}
