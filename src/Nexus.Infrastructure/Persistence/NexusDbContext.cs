using System.Linq.Expressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Nexus.Application.Abstractions;
using Nexus.Domain.Auditing;
using Nexus.Domain.Billing;
using Nexus.Domain.Common;
using Nexus.Domain.Identity;
using Nexus.Domain.Media;
using Nexus.Domain.Posts;
using Nexus.Domain.Site;
using Nexus.Domain.Social;
using Nexus.Domain.Tenants;

namespace Nexus.Infrastructure.Persistence;

public sealed class NexusDbContext(
    DbContextOptions<NexusDbContext> options,
    ICurrentTenant currentTenant,
    IDataProtectionProvider dataProtection)
    : DbContext(options), INexusDbContext, IDataProtectionKeyContext
{
    private const string ProfileKeyPurpose = "Nexus.Tenant.ProviderProfileKey";

    /// <summary>
    /// The tenant every filtered query is scoped to. With no tenant set it is <see cref="Guid.Empty"/>,
    /// which matches no row: tenant data fails closed.
    /// </summary>
    internal Guid CurrentTenantId => currentTenant.TenantId ?? Guid.Empty;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantUser> TenantUsers => Set<TenantUser>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<PlatformAdmin> PlatformAdmins => Set<PlatformAdmin>();
    public DbSet<Theme> Themes => Set<Theme>();
    public DbSet<SiteContent> SiteContents => Set<SiteContent>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<SocialChannel> SocialChannels => Set<SocialChannel>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostMedia> PostMedia => Set<PostMedia>();
    public DbSet<PostTarget> PostTargets => Set<PostTarget>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents => Set<ProcessedWebhookEvent>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Enums are stored as readable strings, so the database stays meaningful without the code.
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.ApplyConfigurationsFromAssembly(typeof(NexusDbContext).Assembly);

        var protector = dataProtection.CreateProtector(ProfileKeyPurpose);
        b.Entity<Tenant>().Property(t => t.ProviderProfileKey)
            .HasConversion(new ValueConverter<string?, string?>(
                v => v == null ? null : protector.Protect(v),
                v => v == null ? null : protector.Unprotect(v)))
            .HasMaxLength(1000);

        // Every tenant-owned entity is filtered by the current tenant.
        foreach (var entityType in b.Model.GetEntityTypes().Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)))
        {
            var method = typeof(NexusDbContext).GetMethod(nameof(TenantFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(entityType.ClrType);
            b.Entity(entityType.ClrType).HasQueryFilter((LambdaExpression)method.Invoke(this, null)!);
            b.Entity(entityType.ClrType).HasIndex(nameof(ITenantOwned.TenantId));
        }
    }

    private Expression<Func<T, bool>> TenantFilter<T>() where T : ITenantOwned =>
        e => e.TenantId == CurrentTenantId;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardTenantWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardTenantWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Stamps the current tenant on new tenant-owned rows and refuses any write that would touch
    /// another tenant's rows, or tenant rows with no tenant set.
    /// </summary>
    private void GuardTenantWrites()
    {
        foreach (EntityEntry<ITenantOwned> entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            var tenantId = currentTenant.TenantId
                ?? throw new InvalidOperationException($"Cannot save {entry.Metadata.ClrType.Name} without a tenant.");

            if (entry.State == EntityState.Added && entry.Entity.TenantId == Guid.Empty)
            {
                entry.Entity.TenantId = tenantId;
            }

            var original = entry.State == EntityState.Added
                ? entry.Entity.TenantId
                : entry.Property(e => e.TenantId).OriginalValue;
            if (entry.Entity.TenantId != tenantId || original != tenantId)
            {
                throw new InvalidOperationException($"Refused to write {entry.Metadata.ClrType.Name} of another tenant.");
            }
        }
    }
}
