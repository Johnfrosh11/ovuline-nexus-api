using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;

namespace Nexus.Infrastructure.Email;

public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>Resend API key. When empty, emails are written to the log instead (development).</summary>
    public string ResendApiKey { get; set; } = string.Empty;

    /// <summary>Sender on a domain verified in Resend, e.g. <c>Nexus Hub &lt;no-reply@yourplatform.com&gt;</c>.</summary>
    public string From { get; set; } = "Nexus <no-reply@localhost>";
}

/// <summary>Sends email through Resend's REST API (https://resend.com/docs/api-reference/emails/send-email).</summary>
public sealed class ResendEmailSender(HttpClient http, IOptions<EmailOptions> options, ILogger<ResendEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "emails")
        {
            Content = JsonContent.Create(new ResendEmail(
                options.Value.From,
                [message.To],
                message.Subject,
                message.Html,
                message.Text,
                message.ReplyTo is null ? null : [message.ReplyTo])),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ResendApiKey);

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            logger.LogError("Resend refused an email: {Status} {Body}", (int)response.StatusCode, body);
            throw new ProviderException("Resend", $"Email could not be sent ({(int)response.StatusCode}).", retryable: (int)response.StatusCode >= 500);
        }
    }

    private sealed record ResendEmail(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("reply_to")] string[]? ReplyTo);
}

/// <summary>Development stand-in: logs emails instead of sending them.</summary>
public sealed class LogEmailSender(ILogger<LogEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        logger.LogWarning("Email not sent (no Resend key). To: {To}; Subject: {Subject}\n{Text}", message.To, message.Subject, message.Text);
        return Task.CompletedTask;
    }
}
