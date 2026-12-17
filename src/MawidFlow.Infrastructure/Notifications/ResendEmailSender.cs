using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MawidFlow.Application.Common.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawidFlow.Infrastructure.Notifications;

public sealed class ResendEmailSender(
    HttpClient httpClient,
    IOptions<ResendOptions> options,
    ILogger<ResendEmailSender> logger) : IEmailSender
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private const int MaxErrorLength = 1000;
    private const int MaxProviderMessageIdLength = 100;

    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var opts = options.Value;
        var apiKey = opts.ApiKey?.Trim() ?? string.Empty;
        var fromAddress = opts.FromAddress?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(fromAddress))
        {
            logger.LogWarning("Resend email delivery skipped because ApiKey or FromAddress is not configured.");
            return new EmailSendResult(
                Succeeded: false,
                Error: "Resend email configuration is incomplete (ApiKey or FromAddress missing).");
        }

        var requestUri = ResolveRequestUri(httpClient, opts.BaseUrl);
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = JsonContent.Create(new ResendSendEmailRequest(
                fromAddress,
                [message.To],
                message.Subject,
                message.HtmlBody))
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var timeoutCts = httpClient.Timeout > DefaultTimeout
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : null;
        if (timeoutCts is not null)
        {
            timeoutCts.CancelAfter(DefaultTimeout);
        }

        var effectiveCt = timeoutCts?.Token ?? ct;

        try
        {
            using var response = await httpClient.SendAsync(request, effectiveCt);
            if (response.IsSuccessStatusCode)
            {
                var providerMessageId = await TryReadProviderMessageIdAsync(response, effectiveCt);
                return new EmailSendResult(
                    Succeeded: true,
                    ProviderMessageId: NotificationErrorSanitizer.Truncate(providerMessageId, MaxProviderMessageIdLength));
            }

            var responseBody = await TryReadBodyAsync(response, effectiveCt);
            var rawError = string.IsNullOrWhiteSpace(responseBody)
                ? $"Resend HTTP {(int)response.StatusCode} ({response.ReasonPhrase})."
                : $"Resend HTTP {(int)response.StatusCode}: {responseBody}";

            logger.LogWarning(
                "Resend email delivery failed with HTTP status {StatusCode}.",
                (int)response.StatusCode);

            return new EmailSendResult(
                Succeeded: false,
                Error: NotificationErrorSanitizer.SanitizeAndTruncate(
                    rawError,
                    apiKey,
                    MaxErrorLength,
                    $"Resend HTTP {(int)response.StatusCode} failed."));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            logger.LogWarning("Resend email delivery timed out ({ExceptionType}).", ex.GetType().Name);
            var rawError = string.IsNullOrWhiteSpace(ex.Message)
                ? "Resend request timed out."
                : $"{ex.GetType().Name}: {ex.Message}";

            return new EmailSendResult(
                Succeeded: false,
                Error: NotificationErrorSanitizer.SanitizeAndTruncate(
                    rawError,
                    apiKey,
                    MaxErrorLength,
                    "Resend request timed out."));
        }
        catch (Exception ex)
        {
            logger.LogWarning("Resend email delivery failed with {ExceptionType}.", ex.GetType().Name);
            return new EmailSendResult(
                Succeeded: false,
                Error: NotificationErrorSanitizer.SanitizeAndTruncate(
                    $"{ex.GetType().Name}: {ex.Message}",
                    apiKey,
                    MaxErrorLength,
                    "Resend email delivery failed."));
        }
    }

    private static Uri ResolveRequestUri(HttpClient client, string? configuredBaseUrl)
    {
        if (client.BaseAddress is not null)
        {
            return new Uri("emails", UriKind.Relative);
        }

        var baseUrl = string.IsNullOrWhiteSpace(configuredBaseUrl)
            ? "https://api.resend.com/"
            : configuredBaseUrl.Trim();
        if (!baseUrl.EndsWith('/'))
        {
            baseUrl += "/";
        }

        return new Uri(new Uri(baseUrl, UriKind.Absolute), "emails");
    }

    private static async Task<string?> TryReadProviderMessageIdAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await TryReadBodyAsync(response, ct);
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<ResendSendEmailResponse>(body);
            return string.IsNullOrWhiteSpace(payload?.Id) ? null : payload.Id.Trim();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<string?> TryReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed record ResendSendEmailRequest(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html);

    private sealed record ResendSendEmailResponse(
        [property: JsonPropertyName("id")] string? Id);
}

internal static class NotificationErrorSanitizer
{
    public static string SanitizeAndTruncate(
        string? rawError,
        string? apiKey,
        int maxLength,
        string fallback)
    {
        var text = string.IsNullOrWhiteSpace(rawError) ? fallback : rawError.Trim();
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            text = text.Replace(apiKey, "[REDACTED]", StringComparison.Ordinal);
            var trimmedKey = apiKey.Trim();
            if (!string.Equals(trimmedKey, apiKey, StringComparison.Ordinal))
            {
                text = text.Replace(trimmedKey, "[REDACTED]", StringComparison.Ordinal);
            }
        }

        return text.Length <= maxLength ? text : text[..maxLength];
    }

    public static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
