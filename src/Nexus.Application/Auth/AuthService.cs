using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Domain.Identity;
using Nexus.Domain.Tenants;

namespace Nexus.Application.Auth;

public sealed record LoginRequest(string Email, string Password);

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, MeResponse User);

public sealed record MeResponse(Guid Id, string Email, string DisplayName, TenantRole Role, Guid TenantId, string TenantName);

public sealed record PasswordResetRequest(string Email);

public sealed record PasswordResetConfirm(string Token, string NewPassword);

public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Issues the hub's access tokens. Implemented in the API (JWT).</summary>
public interface ITokenIssuer
{
    IssuedToken Issue(TenantUser user);
}

public sealed class AuthService(
    INexusDbContext db,
    ICurrentTenant currentTenant,
    ICurrentUser currentUser,
    IPasswordHasher<TenantUser> hasher,
    ITokenIssuer tokens,
    IEmailSender email,
    TimeProvider clock,
    ILogger<AuthService> logger)
{
    public const int MinPasswordLength = 10;
    private static readonly TimeSpan ResetTokenLifetime = TimeSpan.FromHours(1);

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        if (tenant.Status == TenantStatus.Suspended)
        {
            throw new ForbiddenException("This account is suspended. Please contact support.");
        }

        var emailNormalized = NormalizeEmail(request.Email);
        var user = await db.TenantUsers.SingleOrDefaultAsync(u => u.Email == emailNormalized, ct);

        // One message for every failure so the response does not reveal which emails exist.
        const string failure = "Email or password is incorrect.";
        if (user is null || !user.IsActive || string.IsNullOrEmpty(user.PasswordHash))
        {
            // Hash anyway so a missing user takes as long as a wrong password.
            hasher.HashPassword(new TenantUser { Email = emailNormalized, DisplayName = string.Empty }, request.Password ?? string.Empty);
            throw new UnauthorizedException(failure);
        }

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password ?? string.Empty);
        if (result == PasswordVerificationResult.Failed)
        {
            throw new UnauthorizedException(failure);
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, request.Password!);
        }

        user.LastLoginAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var token = tokens.Issue(user);
        return new LoginResponse(token.Token, token.ExpiresAt, ToMe(user, tenant));
    }

    public async Task<MeResponse> MeAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var user = await db.TenantUsers.SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("Please sign in again.");
        var tenant = await db.Tenants.SingleAsync(t => t.Id == user.TenantId, ct);
        return ToMe(user, tenant);
    }

    /// <summary>Emails a reset link if the address belongs to an active user. Always succeeds.</summary>
    public async Task RequestPasswordResetAsync(PasswordResetRequest request, string siteBaseUrl, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var emailNormalized = NormalizeEmail(request.Email);
        var user = await db.TenantUsers.SingleOrDefaultAsync(u => u.Email == emailNormalized && u.IsActive, ct);
        if (user is null)
        {
            logger.LogInformation("Password reset requested for an unknown email in tenant {TenantId}", tenantId);
            return;
        }

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = clock.GetUtcNow();
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            TenantUserId = user.Id,
            TokenHash = Hash(token),
            ExpiresAt = now + ResetTokenLifetime,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        var link = $"{siteBaseUrl.TrimEnd('/')}/hub/reset-password?token={Uri.EscapeDataString(token)}";
        var safeName = System.Net.WebUtility.HtmlEncode(user.DisplayName);
        var safeTenant = System.Net.WebUtility.HtmlEncode(tenant.Name);
        await email.SendAsync(new EmailMessage(
            user.Email,
            $"Reset your {tenant.Name} hub password",
            $"<p>Hello {safeName},</p><p>Someone asked to reset the password for your {safeTenant} hub account. " +
            $"<a href=\"{System.Net.WebUtility.HtmlEncode(link)}\">Choose a new password</a>. The link works for one hour, once.</p>" +
            "<p>If this was not you, ignore this email; your password stays the same.</p>",
            $"Hello {user.DisplayName},\n\nReset your {tenant.Name} hub password here (valid for one hour, once):\n{link}\n\nIf this was not you, ignore this email."),
            ct);
    }

    public async Task ConfirmPasswordResetAsync(PasswordResetConfirm request, CancellationToken ct)
    {
        new Validator()
            .Require(!string.IsNullOrWhiteSpace(request.Token), "token", "Required.")
            .Require(request.NewPassword is { Length: >= MinPasswordLength }, "newPassword", $"Use at least {MinPasswordLength} characters.")
            .MaxLength(request.NewPassword, "newPassword", 200)
            .ThrowIfInvalid();

        var now = clock.GetUtcNow();
        var hash = Hash(request.Token);
        var reset = await db.PasswordResetTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (reset is null || reset.UsedAt is not null || reset.ExpiresAt <= now)
        {
            throw new ValidationException("token", "This reset link has expired or was already used. Ask for a new one.");
        }

        var user = await db.TenantUsers.SingleAsync(u => u.Id == reset.TenantUserId, ct);
        user.PasswordHash = hasher.HashPassword(user, request.NewPassword);
        user.SecurityStamp++;
        reset.UsedAt = now;

        // Any other outstanding links for this user stop working too.
        var others = await db.PasswordResetTokens
            .Where(t => t.TenantUserId == user.Id && t.UsedAt == null && t.Id != reset.Id)
            .ToListAsync(ct);
        others.ForEach(t => t.UsedAt = now);

        await db.SaveChangesAsync(ct);
    }

    public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    internal static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static MeResponse ToMe(TenantUser user, Tenant tenant) =>
        new(user.Id, user.Email, user.DisplayName, user.Role, tenant.Id, tenant.Name);
}
