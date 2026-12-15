using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;
using Nexus.Application.Auth;
using Nexus.Application.Media;
using Nexus.Application.Posts;
using Nexus.Application.Site;
using Nexus.Application.Social;
using Nexus.Domain.Identity;
using Nexus.Domain.Tenants;
using Nexus.Infrastructure.Email;
using Nexus.Infrastructure.Images;
using Nexus.Infrastructure.Jobs;
using Nexus.Infrastructure.Persistence;
using Nexus.Infrastructure.Seeding;
using Nexus.Infrastructure.Social;
using Nexus.Infrastructure.Social.Fake;
using Nexus.Infrastructure.Social.Zernio;
using Nexus.Infrastructure.Storage;
using Nexus.Infrastructure.Tenancy;

namespace Nexus.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config, bool runJobServer)
    {
        var connectionString = DatabaseUrl.ToConnectionString(config.GetConnectionString("Default") ?? config["DATABASE_URL"])
            ?? throw new InvalidOperationException("Set ConnectionStrings:Default (or DATABASE_URL) to the PostgreSQL connection string.");

        services.Configure<PlatformOptions>(config.GetSection(PlatformOptions.Section));
        services.Configure<MediaOptions>(config.GetSection(MediaOptions.Section));
        services.Configure<StorageOptions>(config.GetSection(StorageOptions.Section));
        services.Configure<EmailOptions>(config.GetSection(EmailOptions.Section));
        services.Configure<ZernioOptions>(config.GetSection(ZernioOptions.Section));
        services.Configure<SeedOptions>(config.GetSection(SeedOptions.Section));

        services.AddSingleton(TimeProvider.System);
        services.AddMemoryCache();

        // Tenancy
        services.AddScoped<CurrentTenant>();
        services.AddScoped<ICurrentTenant>(sp => sp.GetRequiredService<CurrentTenant>());
        services.AddScoped<ITenantContextSetter>(sp => sp.GetRequiredService<CurrentTenant>());
        services.AddScoped<ITenantResolver, TenantResolver>();

        // Persistence
        services.AddDbContext<NexusDbContext>(o => o.UseNpgsql(connectionString, npgsql =>
        {
            npgsql.EnableRetryOnFailure(3);
            npgsql.MigrationsHistoryTable("__ef_migrations_history");
        }));
        services.AddScoped<INexusDbContext>(sp => sp.GetRequiredService<NexusDbContext>());
        services.AddDataProtection()
            .SetApplicationName("nexus-api")
            .PersistKeysToDbContext<NexusDbContext>();

        // Application services
        services.AddScoped<IPasswordHasher<TenantUser>, PasswordHasher<TenantUser>>();
        services.AddScoped<AuthService>();
        services.AddScoped<SiteService>();
        services.AddScoped<ContactService>();
        services.AddScoped<MediaService>();
        services.AddScoped<MediaUrls>();
        services.AddScoped<SocialChannelService>();
        services.AddScoped<SocialEventsService>();
        services.AddScoped<PostService>();
        services.AddSingleton<IImageProcessor, ImageSharpProcessor>();

        // Storage
        var storage = config.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new StorageOptions();
        if (string.Equals(storage.Provider, "R2", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IMediaStorage, R2MediaStorage>();
        }
        else
        {
            services.AddSingleton<LocalMediaStorage>();
            services.AddSingleton<IMediaStorage>(sp => sp.GetRequiredService<LocalMediaStorage>());
        }

        // Email
        var email = config.GetSection(EmailOptions.Section).Get<EmailOptions>() ?? new EmailOptions();
        if (string.IsNullOrWhiteSpace(email.ResendApiKey))
        {
            services.AddSingleton<IEmailSender, LogEmailSender>();
        }
        else
        {
            services.AddHttpClient<IEmailSender, ResendEmailSender>(c =>
            {
                c.BaseAddress = new Uri("https://api.resend.com/");
                c.Timeout = TimeSpan.FromSeconds(15);
            });
        }

        // Social posting: one keyed adapter per provider; the factory picks by Tenant.Provider.
        services.AddScoped<ISocialPublisherFactory, SocialPublisherFactory>();
        var zernio = config.GetSection(ZernioOptions.Section).Get<ZernioOptions>() ?? new ZernioOptions();
        if (zernio.UseFake)
        {
            services.AddSingleton<FakeSocialPublisher>();
            services.AddKeyedSingleton<ISocialPublisher>(SocialProvider.Zernio, (sp, _) => sp.GetRequiredService<FakeSocialPublisher>());
        }
        else
        {
            services.AddHttpClient<ZernioPublisher>((sp, c) =>
            {
                var o = sp.GetRequiredService<IOptions<ZernioOptions>>().Value;
                c.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/");
                c.Timeout = TimeSpan.FromSeconds(30);
                c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", o.ApiKey);
            });
            services.AddKeyedTransient<ISocialPublisher>(SocialProvider.Zernio, (sp, _) => sp.GetRequiredService<ZernioPublisher>());
        }

        // Background jobs
        services.AddHangfire(h => h
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(connectionString), new PostgreSqlStorageOptions { SchemaName = "hangfire" }));
        if (runJobServer)
        {
            services.AddHangfireServer(o => o.Queues = ["posts", "default"]);
        }

        services.AddScoped<IBackgroundJobs, HangfireBackgroundJobs>();
        services.AddScoped<TenantJobs>();
        services.AddScoped<PlatformJobs>();
        services.AddSingleton<DataSeeder>();

        return services;
    }
}

/// <summary>Accepts either an Npgsql connection string or a <c>postgresql://</c> URL (Neon and Railway give URLs).</summary>
public static class DatabaseUrl
{
    public static string? ToConnectionString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !(value.StartsWith("postgres://", StringComparison.Ordinal) || value.StartsWith("postgresql://", StringComparison.Ordinal)))
        {
            return value;
        }

        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        };

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(kv[0]);
            var val = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : string.Empty;
            switch (key.ToLowerInvariant())
            {
                case "sslmode":
                    builder.SslMode = Enum.Parse<Npgsql.SslMode>(val.Replace("-", string.Empty), ignoreCase: true);
                    break;
                case "channel_binding":
                    builder.ChannelBinding = Enum.Parse<Npgsql.ChannelBinding>(val, ignoreCase: true);
                    break;
            }
        }

        return builder.ConnectionString;
    }
}
