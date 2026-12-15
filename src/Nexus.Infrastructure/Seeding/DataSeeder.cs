using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Application.Site;
using Nexus.Domain.Identity;
using Nexus.Domain.Site;
using Nexus.Domain.Social;
using Nexus.Domain.Tenants;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Seeding;

public sealed class SeedOptions
{
    public const string Section = "Seed";

    public bool Enabled { get; set; }
    public string TenantSlug { get; set; } = "ovulinenexus";
    public string? CustomDomain { get; set; }
    public string? ContactEmail { get; set; }
    public string? OwnerEmail { get; set; }
    public string OwnerName { get; set; } = "Sis Tolu";

    /// <summary>Optional. Without it the owner sets a password with "Forgot password" on the hub.</summary>
    public string? OwnerPassword { get; set; }
}

/// <summary>
/// Idempotent seed: the shared themes, and tenant #1 (Ovuline Nexus) with placeholder content
/// marked <c>_placeholder</c> so the hub can show what still needs her real content.
/// </summary>
public sealed class DataSeeder(IServiceScopeFactory scopes, IOptions<SeedOptions> options, ILogger<DataSeeder> logger)
{
    public const string ClinicThemeId = "clinic";

    public async Task SeedAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NexusDbContext>();
        await SeedThemesAsync(db, ct);

        var seed = options.Value;
        var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Slug == seed.TenantSlug, ct);
        if (tenant is null)
        {
            tenant = new Tenant
            {
                Name = "Ovuline Nexus",
                Slug = seed.TenantSlug,
                CustomDomain = string.IsNullOrWhiteSpace(seed.CustomDomain) ? null : seed.CustomDomain.Trim().ToLowerInvariant(),
                ThemeId = ClinicThemeId,
                ContactEmail = seed.ContactEmail,
                BrandingJson = Json.Serialize(new Branding
                {
                    Tagline = "Fertility investigations, ovulation monitoring and hormonal testing",
                    Colours = new BrandColours { Primary = "#0E6E6B", Secondary = "#F6EFE9", Accent = "#C8507A" },
                    Contact = new ContactDetails { Email = seed.ContactEmail },
                    Seo = new SeoSettings
                    {
                        Title = "Ovuline Nexus — Fertility & Hormonal Testing",
                        Description = "Medical laboratory science for fertility: investigations, ovulation monitoring, hormonal testing and support through assisted reproductive treatment.",
                    },
                }),
            };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded tenant {Slug} ({TenantId})", tenant.Slug, tenant.Id);
        }

        // Tenant-owned rows are written in a scope that belongs to the tenant.
        using var tenantScope = scopes.CreateScope();
        tenantScope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(tenant.Id);
        var tdb = tenantScope.ServiceProvider.GetRequiredService<NexusDbContext>();
        await SeedTenantContentAsync(tdb, ct);
        await SeedOwnerAsync(tdb, tenantScope.ServiceProvider.GetRequiredService<IPasswordHasher<TenantUser>>(), seed, ct);
    }

    private static async Task SeedThemesAsync(NexusDbContext db, CancellationToken ct)
    {
        if (await db.Themes.AnyAsync(t => t.Id == ClinicThemeId, ct))
        {
            return;
        }

        db.Themes.Add(new Theme
        {
            Id = ClinicThemeId,
            Name = "Clinic",
            DefaultColoursJson = """{"primary":"#0E6E6B","secondary":"#F6EFE9","accent":"#C8507A"}""",
            // Scope doc "Image slots per theme".
            ImageSlotsJson = """
            [
              {"key":"logo","label":"Logo","width":null,"height":null,"notes":"Square or wide, transparent PNG. Also used for the favicon."},
              {"key":"hero","label":"Hero banner","width":1920,"height":800,"notes":"Top of the home page."},
              {"key":"about","label":"About photo","width":1200,"height":900,"notes":"About page."},
              {"key":"service","label":"Service image","width":800,"height":600,"notes":"One per service."},
              {"key":"gallery","label":"Gallery","width":null,"height":null,"notes":"As many as the plan's storage allows."},
              {"key":"share","label":"Social share image","width":1200,"height":630,"notes":"Shown when the site link is shared."}
            ]
            """,
        });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedTenantContentAsync(NexusDbContext db, CancellationToken ct)
    {
        if (!await db.SiteContents.AnyAsync(ct))
        {
            var sections = new (string Page, string Section, object Content)[]
            {
                ("home", "hero", new
                {
                    _placeholder = true,
                    eyebrow = "Medical laboratory science for fertility",
                    heading = "Clear answers on your fertility journey",
                    subheading = "Fertility investigations, ovulation monitoring and hormonal testing, with support through assisted reproductive treatment.",
                    primaryCta = new { label = "Book a test", href = "/contact" },
                    secondaryCta = new { label = "Our services", href = "/services" },
                }),
                ("home", "intro", new
                {
                    _placeholder = true,
                    heading = "Care that starts with accurate results",
                    body = "We combine careful laboratory work with clear explanations, so you and your doctor can plan the next step with confidence.",
                }),
                ("home", "highlights", new
                {
                    _placeholder = true,
                    items = new[]
                    {
                        new { title = "Accurate testing", body = "Quality-controlled laboratory methods." },
                        new { title = "Timely results", body = "Results you can act on within your cycle." },
                        new { title = "Private and respectful", body = "Your information and care stay confidential." },
                    },
                }),
                ("home", "cta", new
                {
                    _placeholder = true,
                    heading = "Ready to take the next step?",
                    body = "Send us a message or call to book an appointment.",
                    buttonLabel = "Contact us",
                    buttonHref = "/contact",
                }),
                ("about", "story", new
                {
                    _placeholder = true,
                    heading = "About Ovuline Nexus",
                    body = "Ovuline Nexus is a medical laboratory science practice focused on fertility investigations, ovulation monitoring, hormonal testing and assisted reproductive treatments.\n\nReplace this text with your own story in the hub.",
                }),
                ("services", "intro", new
                {
                    _placeholder = true,
                    heading = "Our services",
                    body = "Tests and support for every stage of your fertility journey.",
                }),
                ("gallery", "intro", new { _placeholder = true, heading = "Gallery", body = "A look inside our work." }),
                ("contact", "intro", new
                {
                    _placeholder = true,
                    heading = "Contact us",
                    body = "Send a message and we will get back to you.",
                }),
            };

            foreach (var (page, section, content) in sections)
            {
                db.SiteContents.Add(new SiteContent { PageKey = page, Section = section, ContentJson = Json.Serialize(content) });
            }
        }

        if (!await db.Services.AnyAsync(ct))
        {
            var services = new (string Name, string Description)[]
            {
                ("Fertility investigations", "Laboratory investigations that help find the causes of difficulty conceiving, for women and men."),
                ("Ovulation monitoring", "Tracking your cycle to confirm ovulation and find your most fertile days."),
                ("Hormonal testing", "Tests for the hormones that drive fertility and the menstrual cycle."),
                ("Assisted reproductive treatment support", "Laboratory support and monitoring through assisted reproductive treatments."),
            };
            for (var i = 0; i < services.Length; i++)
            {
                db.Services.Add(new Service { Name = services[i].Name, Description = services[i].Description, SortOrder = (i + 1) * 10 });
            }
        }

        if (!await db.SocialChannels.AnyAsync(ct))
        {
            // Scope doc: every network is available and starts off.
            foreach (var platform in SocialPlatformNames.All)
            {
                db.SocialChannels.Add(new SocialChannel { Platform = platform, IsEnabled = false });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedOwnerAsync(NexusDbContext db, IPasswordHasher<TenantUser> hasher, SeedOptions seed, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(seed.OwnerEmail))
        {
            logger.LogWarning("Seed:OwnerEmail is not set; no hub owner was created");
            return;
        }

        var email = seed.OwnerEmail.Trim().ToLowerInvariant();
        if (await db.TenantUsers.AnyAsync(u => u.Email == email, ct))
        {
            return;
        }

        var owner = new TenantUser { Email = email, DisplayName = seed.OwnerName, Role = TenantRole.Owner };
        if (!string.IsNullOrEmpty(seed.OwnerPassword))
        {
            owner.PasswordHash = hasher.HashPassword(owner, seed.OwnerPassword);
        }

        db.TenantUsers.Add(owner);
        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            string.IsNullOrEmpty(seed.OwnerPassword)
                ? "Seeded hub owner {Email} without a password; use Forgot password on the hub to set one"
                : "Seeded hub owner {Email}",
            email);
    }
}
