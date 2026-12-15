using Nexus.Api.Tenancy;
using Nexus.Application.Site;

namespace Nexus.Api.Endpoints;

public static class PublicEndpoints
{
    public static RouteGroupBuilder MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/public").WithTags("Public site").AllowAnonymous().RequireTenant();

        group.MapGet("/site", (SiteService site, CancellationToken ct) => site.GetPublicSiteAsync(ct))
            .WithName("GetPublicSite")
            .WithSummary("Everything a tenant's public website renders: theme, branding, sections, services, gallery.");

        group.MapPost("/contact", async (ContactRequest request, ContactService contact, CancellationToken ct) =>
            {
                await contact.SendAsync(request, ct);
                return Results.NoContent();
            })
            .WithName("SendContactMessage")
            .RequireRateLimiting(RateLimits.Contact);

        return group;
    }
}
