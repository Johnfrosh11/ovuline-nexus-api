using Microsoft.Extensions.Options;
using Nexus.Api.Tenancy;
using Nexus.Application.Abstractions;
using Nexus.Application.Auth;

namespace Nexus.Api.Endpoints;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth").RequireTenant();

        group.MapPost("/login", (LoginRequest request, AuthService auth, CancellationToken ct) => auth.LoginAsync(request, ct))
            .WithName("Login")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimits.Login);

        group.MapPost("/password-reset/request", async (PasswordResetRequest request, AuthService auth, HttpContext http, IOptions<PlatformOptions> platform, CancellationToken ct) =>
            {
                await auth.RequestPasswordResetAsync(request, http.TenantSiteOrigin(platform.Value), ct);
                return Results.Accepted();
            })
            .WithName("RequestPasswordReset")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimits.PasswordReset);

        group.MapPost("/password-reset/confirm", async (PasswordResetConfirm request, AuthService auth, CancellationToken ct) =>
            {
                await auth.ConfirmPasswordResetAsync(request, ct);
                return Results.NoContent();
            })
            .WithName("ConfirmPasswordReset")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimits.PasswordReset);

        group.MapGet("/me", (AuthService auth, CancellationToken ct) => auth.MeAsync(ct))
            .WithName("GetMe")
            .RequireAuthorization();

        return group;
    }
}
