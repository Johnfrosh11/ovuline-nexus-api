using System.Text.Json;
using Nexus.Application.Media;

namespace Nexus.Application.Site;

public sealed class Branding
{
    public string? Tagline { get; set; }
    public BrandColours Colours { get; set; } = new();
    public Guid? LogoAssetId { get; set; }
    public Guid? ShareImageAssetId { get; set; }
    public ContactDetails Contact { get; set; } = new();
    public Dictionary<string, string> SocialLinks { get; set; } = [];
    public SeoSettings Seo { get; set; } = new();
}

public sealed class BrandColours
{
    public string? Primary { get; set; }
    public string? Secondary { get; set; }
    public string? Accent { get; set; }
}

public sealed class ContactDetails
{
    public string? Phone { get; set; }
    public string? WhatsApp { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? OpeningHours { get; set; }
    public string? MapUrl { get; set; }
}

public sealed class SeoSettings
{
    public string? Title { get; set; }
    public string? Description { get; set; }
}

public sealed record ThemeDto(string Id, string Name, JsonElement DefaultColours, JsonElement ImageSlots);

public sealed record SectionDto(string PageKey, string Section, JsonElement Content, Guid? MediaAssetId, ImageDto? Image, DateTimeOffset UpdatedAt);

public sealed record ServiceDto(Guid Id, string Name, string Description, Guid? MediaAssetId, ImageDto? Image, int SortOrder, bool IsActive);

public sealed record PublicBrandingDto(
    string? Tagline,
    BrandColours Colours,
    ImageDto? Logo,
    ImageDto? ShareImage,
    ContactDetails Contact,
    IReadOnlyDictionary<string, string> SocialLinks,
    SeoSettings Seo);

public sealed record PublicSiteDto(
    Guid TenantId,
    string Name,
    string Slug,
    string? CustomDomain,
    ThemeDto Theme,
    PublicBrandingDto Branding,
    IReadOnlyList<SectionDto> Sections,
    IReadOnlyList<ServiceDto> Services,
    IReadOnlyList<ImageDto> Gallery);

public sealed record UpsertSectionRequest(JsonElement Content, Guid? MediaAssetId);

public sealed record UpsertServiceRequest(string Name, string Description, Guid? MediaAssetId, int SortOrder, bool IsActive);

public sealed record ContactRequest(string Name, string Email, string? Phone, string Message, string? Website);
