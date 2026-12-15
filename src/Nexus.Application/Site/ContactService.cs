using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;

namespace Nexus.Application.Site;

/// <summary>Sends the public contact form to the tenant by email.</summary>
public sealed class ContactService(INexusDbContext db, ICurrentTenant currentTenant, IEmailSender email, ILogger<ContactService> logger)
{
    public async Task SendAsync(ContactRequest request, CancellationToken ct)
    {
        // Honeypot: real visitors never see or fill "website"; bots do. Pretend it worked.
        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            logger.LogInformation("Contact form honeypot triggered");
            return;
        }

        new Validator()
            .NotBlank(request.Name, "name", 120)
            .NotBlank(request.Email, "email", 200)
            .Require(request.Email is null || (request.Email.Contains('@') && request.Email.Contains('.')), "email", "Enter a valid email address.")
            .MaxLength(request.Phone, "phone", 40)
            .NotBlank(request.Message, "message", 4000)
            .ThrowIfInvalid();

        var tenantId = currentTenant.RequireTenantId();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId, ct);
        if (string.IsNullOrWhiteSpace(tenant.ContactEmail))
        {
            logger.LogWarning("Tenant {TenantId} has no contact email; contact form message dropped", tenantId);
            throw new ConflictException("The contact form is not set up yet. Please call or message us instead.");
        }

        var senderName = request.Name.Trim();
        var senderEmail = (request.Email ?? string.Empty).Trim();
        var senderPhone = request.Phone?.Trim();
        var body = request.Message.Trim();
        var name = WebUtility.HtmlEncode(senderName);
        var from = WebUtility.HtmlEncode(senderEmail);
        var phone = WebUtility.HtmlEncode(senderPhone ?? "-");
        var message = WebUtility.HtmlEncode(body)!.Replace("\n", "<br>");
        await email.SendAsync(new EmailMessage(
            tenant.ContactEmail,
            $"New website message from {senderName}",
            $"<p><strong>{name}</strong> ({from}, {phone}) wrote:</p><p>{message}</p>",
            $"{senderName} ({senderEmail}, {senderPhone ?? "-"}) wrote:\n\n{body}",
            ReplyTo: senderEmail),
            ct);
    }
}
