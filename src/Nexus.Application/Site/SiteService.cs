using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Application.Media;
using Nexus.Domain.Media;
using Nexus.Domain.Site;

namespace Nexus.Application.Site;

public sealed partial class SiteService(
    INexusDbContext db,
    ICurrentTenant currentTenant,
    MediaUrls urls,
    TimeProvider clock)
{
    /// <summary>Pages the site engine renders (scope doc: home, services, about, gallery, contact, optional blog).</summary>
    public static readonly IReadOnlySet<string> PageKeys = new HashSet<string> { "home", "services", "about", "gallery", "contact", "blog" };

    private const int MaxSectionJsonBytes = 20_000;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex SectionKey();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColour();

    public async Task<PublicSiteDto> GetPublicSiteAsync(CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId, ct);
        var theme = await db.Themes.AsNoTracking().SingleAsync(t => t.Id == tenant.ThemeId, ct);
        var branding = Json.Deserialize<Branding>(tenant.BrandingJson);

        var sections = await db.SiteContents.AsNoTracking().OrderBy(s => s.PageKey).ThenBy(s => s.Section).ToListAsync(ct);
        var services = await db.Services.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync(ct);
        var gallery = await db.MediaAssets.AsNoTracking()
            .Where(a => a.InGallery && a.Status == MediaAssetStatus.Ready)
            .OrderByDescending(a => a.UploadedAt)
            .ToListAsync(ct);

        var referenced = sections.Select(s => s.MediaAssetId)
            .Concat(services.Select(s => s.MediaAssetId))
            .Append(branding.LogoAssetId)
            .Append(branding.ShareImageAssetId)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var assets = await LoadAssetsAsync(referenced, ct);

        return new PublicSiteDto(
            tenant.Id,
            tenant.Name,
            tenant.Slug,
            tenant.CustomDomain,
            ToThemeDto(theme),
            new PublicBrandingDto(
                branding.Tagline,
                branding.Colours,
                Image(assets, branding.LogoAssetId),
                Image(assets, branding.ShareImageAssetId),
                branding.Contact,
                branding.SocialLinks,
                branding.Seo),
            sections.Select(s => ToSectionDto(s, assets)).ToList(),
            services.Select(s => ToServiceDto(s, assets)).ToList(),
            gallery.Select(urls.ToImage).OfType<ImageDto>().ToList());
    }

    public async Task<ThemeDto> GetThemeAsync(CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var themeId = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.ThemeId).SingleAsync(ct);
        return ToThemeDto(await db.Themes.AsNoTracking().SingleAsync(t => t.Id == themeId, ct));
    }

    public async Task<Branding> GetBrandingAsync(CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var json = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.BrandingJson).SingleAsync(ct);
        return Json.Deserialize<Branding>(json);
    }

    public async Task<Branding> UpdateBrandingAsync(Branding branding, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var v = new Validator()
            .MaxLength(branding.Tagline, "tagline", 200)
            .MaxLength(branding.Seo.Title, "seo.title", 70)
            .MaxLength(branding.Seo.Description, "seo.description", 160)
            .MaxLength(branding.Contact.Phone, "contact.phone", 40)
            .MaxLength(branding.Contact.WhatsApp, "contact.whatsApp", 40)
            .MaxLength(branding.Contact.Email, "contact.email", 200)
            .MaxLength(branding.Contact.Address, "contact.address", 300)
            .MaxLength(branding.Contact.OpeningHours, "contact.openingHours", 300)
            .Require(branding.SocialLinks.Count <= 20, "socialLinks", "At most 20 links.");
        foreach (var (name, value) in new[] { ("primary", branding.Colours.Primary), ("secondary", branding.Colours.Secondary), ("accent", branding.Colours.Accent) })
        {
            v.Require(value is null || HexColour().IsMatch(value), $"colours.{name}", "Use a colour like #1A7F64.");
        }

        foreach (var (key, url) in branding.SocialLinks)
        {
            v.Require(IsHttpUrl(url), $"socialLinks.{key}", "Use a full https:// link.");
        }

        v.Require(branding.Contact.MapUrl is null || IsHttpUrl(branding.Contact.MapUrl), "contact.mapUrl", "Use a full https:// link.");
        v.ThrowIfInvalid();

        await RequireOwnAssetsAsync(ct, branding.LogoAssetId, branding.ShareImageAssetId);

        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        tenant.BrandingJson = Json.Serialize(branding);
        await db.SaveChangesAsync(ct);
        return branding;
    }

    public async Task<IReadOnlyList<SectionDto>> GetSectionsAsync(CancellationToken ct)
    {
        var sections = await db.SiteContents.AsNoTracking().OrderBy(s => s.PageKey).ThenBy(s => s.Section).ToListAsync(ct);
        var assets = await LoadAssetsAsync(sections.Select(s => s.MediaAssetId).OfType<Guid>().ToList(), ct);
        return sections.Select(s => ToSectionDto(s, assets)).ToList();
    }

    public async Task<SectionDto> UpsertSectionAsync(string pageKey, string section, UpsertSectionRequest request, CancellationToken ct)
    {
        var raw = request.Content.ValueKind == JsonValueKind.Object ? request.Content.GetRawText() : null;
        new Validator()
            .Require(PageKeys.Contains(pageKey), "pageKey", "Unknown page.")
            .Require(SectionKey().IsMatch(section), "section", "Use lower-case letters, numbers and dashes.")
            .Require(raw is not null, "content", "Send the section as a JSON object.")
            .Require(raw is null || raw.Length <= MaxSectionJsonBytes, "content", "This section is too long.")
            .ThrowIfInvalid();

        await RequireOwnAssetsAsync(ct, request.MediaAssetId);

        var row = await db.SiteContents.SingleOrDefaultAsync(s => s.PageKey == pageKey && s.Section == section, ct);
        if (row is null)
        {
            row = new SiteContent { PageKey = pageKey, Section = section };
            db.SiteContents.Add(row);
        }

        row.ContentJson = raw!;
        row.MediaAssetId = request.MediaAssetId;
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var assets = await LoadAssetsAsync(row.MediaAssetId is { } id ? [id] : [], ct);
        return ToSectionDto(row, assets);
    }

    public async Task<IReadOnlyList<ServiceDto>> ListServicesAsync(CancellationToken ct)
    {
        var services = await db.Services.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync(ct);
        var assets = await LoadAssetsAsync(services.Select(s => s.MediaAssetId).OfType<Guid>().ToList(), ct);
        return services.Select(s => ToServiceDto(s, assets)).ToList();
    }

    public async Task<ServiceDto> CreateServiceAsync(UpsertServiceRequest request, CancellationToken ct)
    {
        ValidateService(request);
        await RequireOwnAssetsAsync(ct, request.MediaAssetId);
        var service = new Service { Name = request.Name.Trim() };
        Apply(service, request);
        db.Services.Add(service);
        await db.SaveChangesAsync(ct);
        return ToServiceDto(service, await LoadAssetsAsync(service.MediaAssetId is { } id ? [id] : [], ct));
    }

    public async Task<ServiceDto> UpdateServiceAsync(Guid id, UpsertServiceRequest request, CancellationToken ct)
    {
        ValidateService(request);
        await RequireOwnAssetsAsync(ct, request.MediaAssetId);
        var service = await db.Services.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Service");
        Apply(service, request);
        await db.SaveChangesAsync(ct);
        return ToServiceDto(service, await LoadAssetsAsync(service.MediaAssetId is { } assetId ? [assetId] : [], ct));
    }

    public async Task DeleteServiceAsync(Guid id, CancellationToken ct)
    {
        var service = await db.Services.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Service");
        db.Services.Remove(service);
        await db.SaveChangesAsync(ct);
    }

    private static void ValidateService(UpsertServiceRequest request) =>
        new Validator()
            .NotBlank(request.Name, "name", 120)
            .MaxLength(request.Description, "description", 2000)
            .Require(request.SortOrder is >= 0 and <= 10_000, "sortOrder", "Use a number from 0 to 10000.")
            .ThrowIfInvalid();

    private static void Apply(Service service, UpsertServiceRequest request)
    {
        service.Name = request.Name.Trim();
        service.Description = request.Description?.Trim() ?? string.Empty;
        service.MediaAssetId = request.MediaAssetId;
        service.SortOrder = request.SortOrder;
        service.IsActive = request.IsActive;
    }

    /// <summary>Refuses asset ids that are not in this tenant's library (the query filter hides other tenants').</summary>
    private async Task RequireOwnAssetsAsync(CancellationToken ct, params Guid?[] ids)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        if (wanted.Count == 0)
        {
            return;
        }

        var found = await db.MediaAssets.CountAsync(a => wanted.Contains(a.Id), ct);
        if (found != wanted.Count)
        {
            throw new ValidationException("mediaAssetId", "Pick an image from your media library.");
        }
    }

    private async Task<Dictionary<Guid, MediaAsset>> LoadAssetsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        ids.Count == 0
            ? []
            : await db.MediaAssets.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);

    private ImageDto? Image(Dictionary<Guid, MediaAsset> assets, Guid? id) =>
        id is { } key && assets.TryGetValue(key, out var asset) ? urls.ToImage(asset) : null;

    private SectionDto ToSectionDto(SiteContent s, Dictionary<Guid, MediaAsset> assets)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(s.ContentJson) ? "{}" : s.ContentJson);
        return new SectionDto(s.PageKey, s.Section, doc.RootElement.Clone(), s.MediaAssetId, Image(assets, s.MediaAssetId), s.UpdatedAt);
    }

    private ServiceDto ToServiceDto(Service s, Dictionary<Guid, MediaAsset> assets) =>
        new(s.Id, s.Name, s.Description, s.MediaAssetId, Image(assets, s.MediaAssetId), s.SortOrder, s.IsActive);

    private static ThemeDto ToThemeDto(Theme theme)
    {
        using var colours = JsonDocument.Parse(theme.DefaultColoursJson);
        using var slots = JsonDocument.Parse(theme.ImageSlotsJson);
        return new ThemeDto(theme.Id, theme.Name, colours.RootElement.Clone(), slots.RootElement.Clone());
    }

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}
