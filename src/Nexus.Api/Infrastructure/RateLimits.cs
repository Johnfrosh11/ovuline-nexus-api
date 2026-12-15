using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Nexus.Api.Tenancy;

namespace Nexus.Api;

public static class RateLimits
{
    public const string Login = "login";
    public const string PasswordReset = "password-reset";
    public const string Contact = "contact";

    public static IServiceCollection AddNexusRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(Login, ctx => Fixed(ctx, 10, TimeSpan.FromMinutes(5)));
            o.AddPolicy(PasswordReset, ctx => Fixed(ctx, 5, TimeSpan.FromMinutes(15)));
            o.AddPolicy(Contact, ctx => Fixed(ctx, 5, TimeSpan.FromMinutes(10)));
        });

    /// <summary>
    /// Partitions by the visitor's IP (forwarded by the Next.js server) and the site host,
    /// so one visitor cannot exhaust another site's allowance.
    /// </summary>
    private static RateLimitPartition<string> Fixed(HttpContext ctx, int permits, TimeSpan window)
    {
        var ip = ctx.Request.Headers["X-Visitor-IP"].FirstOrDefault() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var host = ctx.Request.Headers[TenantMiddleware.HostHeader].FirstOrDefault() ?? string.Empty;
        return RateLimitPartition.GetFixedWindowLimiter($"{ip}|{host}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = window,
            QueueLimit = 0,
        });
    }
}
