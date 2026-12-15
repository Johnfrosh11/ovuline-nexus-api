using Microsoft.IdentityModel.JsonWebTokens;
using Nexus.Api.Auth;
using Nexus.Application.Abstractions;
using Nexus.Infrastructure.Tenancy;

namespace Nexus.Api.Tenancy;

/// <summary>
/// Sets the request's tenant. A signed-in hub user's tenant comes from the token; otherwise the
/// tenant comes from <c>X-Tenant-Host</c> (set by the Next.js server from the visitor's host).
/// When both are present they must agree, so a token never works on another tenant's site.
/// </summary>
public sealed class TenantMiddleware(RequestDelegate next)
{
    public const string HostHeader = "X-Tenant-Host";
    public const string ResolvedHostItem = "nexus.tenant-host";

    public async Task InvokeAsync(HttpContext context, ITenantResolver resolver, ITenantContextSetter setter)
    {
        var host = context.Request.Headers[HostHeader].FirstOrDefault();
        var resolved = string.IsNullOrEmpty(host) ? null : await resolver.ResolveAsync(host, context.RequestAborted);
        if (resolved is not null)
        {
            context.Items[ResolvedHostItem] = TenantResolver.Normalize(host);
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            if (!Guid.TryParse(context.User.FindFirst(NexusClaims.TenantId)?.Value, out var claimTenant))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            if (resolved is not null && resolved.Id != claimTenant)
            {
                await Results.Problem(
                    title: "Wrong site",
                    detail: "This sign-in belongs to another site. Sign in again here.",
                    statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
                return;
            }

            setter.SetTenant(claimTenant);
        }
        else if (resolved is not null)
        {
            setter.SetTenant(resolved.Id);
        }

        await next(context);
    }
}

public static class TenantEndpointExtensions
{
    /// <summary>Answers 404 when the request has no tenant (unknown host).</summary>
    public static TBuilder RequireTenant<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var tenant = ctx.HttpContext.RequestServices.GetRequiredService<ICurrentTenant>();
            return tenant.TenantId is null
                ? Results.Problem(title: "Site not found", detail: "No site is set up for this address.", statusCode: StatusCodes.Status404NotFound)
                : await next(ctx);
        });

    /// <summary>The <c>scheme://host</c> of the tenant site this request came through, e.g. for links in emails.</summary>
    public static string TenantSiteOrigin(this HttpContext context, PlatformOptions platform) =>
        context.Items[TenantMiddleware.ResolvedHostItem] is string host
            ? $"{platform.PublicScheme}://{host}"
            : throw new Nexus.Application.Common.ValidationException(TenantMiddleware.HostHeader, "Send the site's host.");
}
