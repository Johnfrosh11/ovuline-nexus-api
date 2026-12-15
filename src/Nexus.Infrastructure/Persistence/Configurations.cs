using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexus.Domain.Auditing;
using Nexus.Domain.Billing;
using Nexus.Domain.Identity;
using Nexus.Domain.Media;
using Nexus.Domain.Posts;
using Nexus.Domain.Site;
using Nexus.Domain.Social;
using Nexus.Domain.Tenants;

namespace Nexus.Infrastructure.Persistence;

internal sealed class TenantConfig : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.Property(t => t.Name).HasMaxLength(200);
        b.Property(t => t.Slug).HasMaxLength(63);
        b.HasIndex(t => t.Slug).IsUnique();
        b.Property(t => t.CustomDomain).HasMaxLength(253);
        b.HasIndex(t => t.CustomDomain).IsUnique();
        b.Property(t => t.ThemeId).HasMaxLength(40);
        b.Property(t => t.ContactEmail).HasMaxLength(200);
        b.Property(t => t.BrandingJson).HasColumnType("jsonb");
        b.HasOne<Theme>().WithMany().HasForeignKey(t => t.ThemeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Plan>().WithMany().HasForeignKey(t => t.PlanId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TenantUserConfig : IEntityTypeConfiguration<TenantUser>
{
    public void Configure(EntityTypeBuilder<TenantUser> b)
    {
        b.Property(u => u.Email).HasMaxLength(200);
        b.Property(u => u.DisplayName).HasMaxLength(120);
        b.Property(u => u.PasswordHash).HasMaxLength(500);
        b.HasIndex(u => new { u.TenantId, u.Email }).IsUnique();
        b.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PasswordResetTokenConfig : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> b)
    {
        b.Property(t => t.TokenHash).HasMaxLength(64);
        b.HasIndex(t => t.TokenHash).IsUnique();
        b.HasOne<TenantUser>().WithMany().HasForeignKey(t => t.TenantUserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PlatformAdminConfig : IEntityTypeConfiguration<PlatformAdmin>
{
    public void Configure(EntityTypeBuilder<PlatformAdmin> b)
    {
        b.Property(a => a.Email).HasMaxLength(200);
        b.HasIndex(a => a.Email).IsUnique();
        b.Property(a => a.PasswordHash).HasMaxLength(500);
    }
}

internal sealed class ThemeConfig : IEntityTypeConfiguration<Theme>
{
    public void Configure(EntityTypeBuilder<Theme> b)
    {
        b.Property(t => t.Id).HasMaxLength(40);
        b.Property(t => t.Name).HasMaxLength(100);
        b.Property(t => t.DefaultColoursJson).HasColumnType("jsonb");
        b.Property(t => t.ImageSlotsJson).HasColumnType("jsonb");
    }
}

internal sealed class SiteContentConfig : IEntityTypeConfiguration<SiteContent>
{
    public void Configure(EntityTypeBuilder<SiteContent> b)
    {
        b.Property(s => s.PageKey).HasMaxLength(40);
        b.Property(s => s.Section).HasMaxLength(40);
        b.Property(s => s.ContentJson).HasColumnType("jsonb");
        b.HasIndex(s => new { s.TenantId, s.PageKey, s.Section }).IsUnique();
        b.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<MediaAsset>().WithMany().HasForeignKey(s => s.MediaAssetId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class ServiceConfig : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> b)
    {
        b.Property(s => s.Name).HasMaxLength(120);
        b.Property(s => s.Description).HasMaxLength(2000);
        b.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<MediaAsset>().WithMany().HasForeignKey(s => s.MediaAssetId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class MediaAssetConfig : IEntityTypeConfiguration<MediaAsset>
{
    public void Configure(EntityTypeBuilder<MediaAsset> b)
    {
        b.Property(a => a.BlobPath).HasMaxLength(500);
        b.Property(a => a.ContentType).HasMaxLength(100);
        b.Property(a => a.VariantsJson).HasColumnType("jsonb");
        b.Property(a => a.AltText).HasMaxLength(300);
        b.HasOne<Tenant>().WithMany().HasForeignKey(a => a.TenantId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SocialChannelConfig : IEntityTypeConfiguration<SocialChannel>
{
    public void Configure(EntityTypeBuilder<SocialChannel> b)
    {
        b.Property(c => c.ExternalAccountId).HasMaxLength(200);
        b.Property(c => c.AccountName).HasMaxLength(200);
        b.HasIndex(c => new { c.TenantId, c.Platform }).IsUnique();
        b.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PostConfig : IEntityTypeConfiguration<Post>
{
    public void Configure(EntityTypeBuilder<Post> b)
    {
        b.Property(p => p.Text).HasMaxLength(5000);
        b.Property(p => p.ExternalPostId).HasMaxLength(200);
        b.Property(p => p.JobId).HasMaxLength(100);
        b.HasIndex(p => p.ExternalPostId);
        b.HasIndex(p => new { p.TenantId, p.CreatedAt });
        b.HasIndex(p => p.Status);
        b.HasMany(p => p.Media).WithOne().HasForeignKey(m => m.PostId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(p => p.Targets).WithOne().HasForeignKey(t => t.PostId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<TenantUser>().WithMany().HasForeignKey(p => p.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PostMediaConfig : IEntityTypeConfiguration<PostMedia>
{
    public void Configure(EntityTypeBuilder<PostMedia> b)
    {
        b.Property(m => m.BlobUrl).HasMaxLength(500);
        b.Property(m => m.ContentType).HasMaxLength(100);
        b.HasOne<MediaAsset>().WithMany().HasForeignKey(m => m.MediaAssetId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class PostTargetConfig : IEntityTypeConfiguration<PostTarget>
{
    public void Configure(EntityTypeBuilder<PostTarget> b)
    {
        b.Property(t => t.ExternalPostId).HasMaxLength(200);
        b.Property(t => t.PostUrl).HasMaxLength(1000);
        b.Property(t => t.Error).HasMaxLength(1000);
        b.HasIndex(t => new { t.PostId, t.Platform }).IsUnique();
    }
}

internal sealed class PlanConfig : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> b)
    {
        b.Property(p => p.Name).HasMaxLength(60);
        b.Property(p => p.PaystackPlanCode).HasMaxLength(100);
        b.Property(p => p.PriceNgn).HasPrecision(14, 2);
    }
}

internal sealed class SubscriptionConfig : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> b)
    {
        b.Property(s => s.PaystackSubscriptionCode).HasMaxLength(100);
        b.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Plan>().WithMany().HasForeignKey(s => s.PlanId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentConfig : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.Property(p => p.Reference).HasMaxLength(100);
        b.HasIndex(p => p.Reference).IsUnique();
        b.Property(p => p.AmountNgn).HasPrecision(14, 2);
        b.HasOne<Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AuditLogConfig : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.Property(a => a.Action).HasMaxLength(100);
        b.Property(a => a.Details).HasMaxLength(4000);
        b.HasIndex(a => new { a.TenantId, a.At });
    }
}

internal sealed class ProcessedWebhookEventConfig : IEntityTypeConfiguration<ProcessedWebhookEvent>
{
    public void Configure(EntityTypeBuilder<ProcessedWebhookEvent> b)
    {
        b.HasKey(e => new { e.Provider, e.EventId });
        b.Property(e => e.Provider).HasMaxLength(40);
        b.Property(e => e.EventId).HasMaxLength(200);
    }
}
