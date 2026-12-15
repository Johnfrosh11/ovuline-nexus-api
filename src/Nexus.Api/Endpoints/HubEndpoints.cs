using Microsoft.Extensions.Options;
using Nexus.Api.Tenancy;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Application.Media;
using Nexus.Application.Posts;
using Nexus.Application.Site;
using Nexus.Application.Social;
using Nexus.Domain.Social;

namespace Nexus.Api.Endpoints;

public static class HubEndpoints
{
    public static RouteGroupBuilder MapHubEndpoints(this IEndpointRouteBuilder app)
    {
        var hub = app.MapGroup("/api/hub").RequireAuthorization().RequireTenant();

        var site = hub.MapGroup("/site").WithTags("Hub: site");
        site.MapGet("/theme", (SiteService s, CancellationToken ct) => s.GetThemeAsync(ct)).WithName("GetTheme");
        site.MapGet("/branding", (SiteService s, CancellationToken ct) => s.GetBrandingAsync(ct)).WithName("GetBranding");
        site.MapPut("/branding", (Branding body, SiteService s, CancellationToken ct) => s.UpdateBrandingAsync(body, ct)).WithName("UpdateBranding");
        site.MapGet("/sections", (SiteService s, CancellationToken ct) => s.GetSectionsAsync(ct)).WithName("ListSections");
        site.MapPut("/sections/{pageKey}/{section}", (string pageKey, string section, UpsertSectionRequest body, SiteService s, CancellationToken ct) =>
            s.UpsertSectionAsync(pageKey, section, body, ct)).WithName("UpsertSection");

        var services = hub.MapGroup("/services").WithTags("Hub: services");
        services.MapGet("/", (SiteService s, CancellationToken ct) => s.ListServicesAsync(ct)).WithName("ListServices");
        services.MapPost("/", async (UpsertServiceRequest body, SiteService s, CancellationToken ct) =>
        {
            var created = await s.CreateServiceAsync(body, ct);
            return Results.Created($"/api/hub/services/{created.Id}", created);
        }).WithName("CreateService").Produces<ServiceDto>(StatusCodes.Status201Created);
        services.MapPut("/{id:guid}", (Guid id, UpsertServiceRequest body, SiteService s, CancellationToken ct) => s.UpdateServiceAsync(id, body, ct)).WithName("UpdateService");
        services.MapDelete("/{id:guid}", async (Guid id, SiteService s, CancellationToken ct) =>
        {
            await s.DeleteServiceAsync(id, ct);
            return Results.NoContent();
        }).WithName("DeleteService").Produces(StatusCodes.Status204NoContent);

        var media = hub.MapGroup("/media").WithTags("Hub: media");
        media.MapGet("/", (MediaService m, CancellationToken ct) => m.ListAsync(ct)).WithName("ListMedia");
        media.MapPost("/uploads", (CreateUploadRequest body, MediaService m, CancellationToken ct) => m.CreateUploadAsync(body, ct)).WithName("CreateMediaUpload");
        media.MapPost("/{id:guid}/complete", (Guid id, CompleteUploadRequest body, MediaService m, CancellationToken ct) => m.CompleteUploadAsync(id, body, ct)).WithName("CompleteMediaUpload");
        media.MapPut("/{id:guid}", (Guid id, UpdateMediaRequest body, MediaService m, CancellationToken ct) => m.UpdateAsync(id, body, ct)).WithName("UpdateMedia");
        media.MapDelete("/{id:guid}", async (Guid id, MediaService m, CancellationToken ct) =>
        {
            await m.DeleteAsync(id, ct);
            return Results.NoContent();
        }).WithName("DeleteMedia").Produces(StatusCodes.Status204NoContent);

        var social = hub.MapGroup("/social").WithTags("Hub: social");
        social.MapGet("/channels", (SocialChannelService s, CancellationToken ct) => s.ListAsync(ct)).WithName("ListChannels");
        social.MapPut("/channels/{platform}", (string platform, SetChannelRequest body, SocialChannelService s, CancellationToken ct) =>
            s.SetEnabledAsync(ParsePlatform(platform), body, ct)).WithName("SetChannel");
        social.MapPost("/channels/{platform}/connect", (string platform, ConnectRequest body, SocialChannelService s, HttpContext http, IOptions<PlatformOptions> options, CancellationToken ct) =>
            s.ConnectAsync(ParsePlatform(platform), body, http.TenantSiteOrigin(options.Value), ct)).WithName("ConnectChannel");
        social.MapPost("/sync", (SocialChannelService s, CancellationToken ct) => s.SyncAsync(ct)).WithName("SyncChannels");

        var posts = hub.MapGroup("/posts").WithTags("Hub: posts");
        posts.MapGet("/", (PostService p, CancellationToken ct, int page = 1, int pageSize = 20) => p.ListAsync(page, pageSize, ct)).WithName("ListPosts");
        posts.MapGet("/{id:guid}", (Guid id, PostService p, CancellationToken ct) => p.GetAsync(id, ct)).WithName("GetPost");
        posts.MapPost("/check", (CheckPostRequest body, PostService p, CancellationToken ct) => p.CheckAsync(body, ct)).WithName("CheckPost");
        posts.MapPost("/media-uploads", (CreatePostMediaUploadRequest body, PostService p) => p.CreateMediaUpload(body)).WithName("CreatePostMediaUpload");
        posts.MapPost("/", async (CreatePostRequest body, PostService p, CancellationToken ct) =>
        {
            var created = await p.CreateAsync(body, ct);
            return Results.Created($"/api/hub/posts/{created.Id}", created);
        }).WithName("CreatePost").Produces<PostDto>(StatusCodes.Status201Created);
        posts.MapDelete("/{id:guid}", async (Guid id, PostService p, CancellationToken ct) =>
        {
            await p.CancelAsync(id, ct);
            return Results.NoContent();
        }).WithName("CancelPost").Produces(StatusCodes.Status204NoContent);

        return hub;
    }

    private static SocialPlatform ParsePlatform(string slug) =>
        SocialPlatformNames.TryParseSlug(slug, out var platform)
            ? platform
            : throw new NotFoundException($"Network \"{slug}\"");
}
