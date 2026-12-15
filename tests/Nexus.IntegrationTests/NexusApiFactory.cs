using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexus.Application.Abstractions;
using Nexus.Application.Auth;
using Nexus.Domain.Identity;
using Nexus.Domain.Site;
using Nexus.Domain.Tenants;
using Nexus.Infrastructure.Jobs;
using Nexus.Infrastructure.Persistence;
using Npgsql;

namespace Nexus.IntegrationTests;

/// <summary>
/// Runs the real API against a fresh PostgreSQL database per test class. Set
/// <c>NEXUS_TEST_POSTGRES</c> to point at a server (default: local postgres/postgres).
/// </summary>
public sealed class NexusApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string RootDomain = "nexus.test";

    private readonly string _database = $"nexus_test_{Guid.NewGuid():N}";
    private readonly string _server = Environment.GetEnvironmentVariable("NEXUS_TEST_POSTGRES")
        ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres";
    private readonly string _mediaRoot = Path.Combine(Path.GetTempPath(), "nexus-test-media", Guid.NewGuid().ToString("N"));

    public RecordingJobs Jobs { get; } = new();
    public RecordingEmail Emails { get; } = new();
    public const string WebhookSecret = "whsec_dGVzdC1zZWNyZXQtdGVzdC1zZWNyZXQtdGVzdC1zZWM=";

    public string ConnectionString => $"{_server};Database={_database}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Platform:RootDomain", RootDomain);
        builder.UseSetting("Platform:PublicScheme", "https");
        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-0123456789abcdef");
        builder.UseSetting("Storage:Provider", "Local");
        builder.UseSetting("Storage:Local:RootPath", _mediaRoot);
        builder.UseSetting("Storage:Local:PublicBaseUrl", "http://localhost");
        builder.UseSetting("Zernio:UseFake", "true");
        builder.UseSetting("Zernio:WebhookSecret", WebhookSecret);
        builder.UseSetting("Jobs:RunServer", "false");
        builder.UseSetting("Seed:Enabled", "false");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IBackgroundJobs>();
            services.AddSingleton<IBackgroundJobs>(Jobs);
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }

    public async Task InitializeAsync()
    {
        await using var conn = new NpgsqlConnection(_server);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", conn);
        await cmd.ExecuteNonQueryAsync();
        _ = Server; // Starts the host, which applies migrations.
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(_server);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
        if (Directory.Exists(_mediaRoot))
        {
            Directory.Delete(_mediaRoot, recursive: true);
        }
    }

    /// <summary>Creates a tenant with an owner; returns its id and host.</summary>
    public async Task<TestTenant> CreateTenantAsync(string slug, string password = "correct-horse-battery")
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NexusDbContext>();
        if (!await db.Themes.AnyAsync(t => t.Id == "clinic"))
        {
            db.Themes.Add(new Theme { Id = "clinic", Name = "Clinic" });
            await db.SaveChangesAsync();
        }

        var tenant = new Tenant { Name = slug, Slug = slug, ThemeId = "clinic", ContactEmail = $"hello@{slug}.test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        using var tenantScope = Services.CreateScope();
        tenantScope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(tenant.Id);
        var tdb = tenantScope.ServiceProvider.GetRequiredService<NexusDbContext>();
        var hasher = tenantScope.ServiceProvider.GetRequiredService<IPasswordHasher<TenantUser>>();
        var owner = new TenantUser { Email = $"owner@{slug}.test", DisplayName = "Owner", Role = TenantRole.Owner };
        owner.PasswordHash = hasher.HashPassword(owner, password);
        tdb.TenantUsers.Add(owner);
        await tdb.SaveChangesAsync();

        return new TestTenant(tenant.Id, slug, $"{slug}.{RootDomain}", owner.Email, password);
    }

    /// <summary>A client that talks to the API as the Next.js server would for this tenant's host.</summary>
    public HttpClient ClientFor(TestTenant tenant, string? token = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Tenant-Host", tenant.Host);
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    public async Task<string> LoginAsync(TestTenant tenant)
    {
        var response = await ClientFor(tenant).PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail, tenant.Password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponse>(TestJson.Options))!.AccessToken;
    }

    /// <summary>Runs queued jobs in fresh scopes, as Hangfire would, until none are left.</summary>
    public async Task RunJobsAsync()
    {
        while (Jobs.TryDequeue(out var job))
        {
            using var scope = Services.CreateScope();
            var jobs = scope.ServiceProvider.GetRequiredService<TenantJobs>();
            await job(jobs);
        }
    }

    /// <summary>A scope bound to a tenant, for direct database checks.</summary>
    public (IServiceScope Scope, NexusDbContext Db) TenantDb(Guid tenantId)
    {
        var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(tenantId);
        return (scope, scope.ServiceProvider.GetRequiredService<NexusDbContext>());
    }
}

public sealed record TestTenant(Guid Id, string Slug, string Host, string OwnerEmail, string Password);

public sealed class RecordingJobs : IBackgroundJobs
{
    private readonly ConcurrentQueue<Func<TenantJobs, Task>> _queue = new();

    public List<string> Cancelled { get; } = [];

    public bool TryDequeue(out Func<TenantJobs, Task> job) => _queue.TryDequeue(out job!);

    public int Pending => _queue.Count;

    public string EnqueuePublishPost(Guid tenantId, Guid postId, DateTimeOffset? runAt)
    {
        _queue.Enqueue(j => j.PublishPostAsync(tenantId, postId, CancellationToken.None));
        return $"job-{postId}";
    }

    public void Cancel(string jobId) => Cancelled.Add(jobId);

    public void EnqueueImageVariants(Guid tenantId, Guid mediaAssetId) =>
        _queue.Enqueue(j => j.ProcessImageAsync(tenantId, mediaAssetId, CancellationToken.None));

    public void EnqueueSyncPostStatus(Guid tenantId, Guid postId, TimeSpan? delay = null) =>
        _queue.Enqueue(j => j.SyncPostStatusAsync(tenantId, postId, CancellationToken.None));

    public void EnqueueSyncChannels(Guid tenantId) =>
        _queue.Enqueue(j => j.SyncChannelsAsync(tenantId, CancellationToken.None));
}

public sealed class RecordingEmail : IEmailSender
{
    public ConcurrentBag<EmailMessage> Sent { get; } = [];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Sent.Add(message);
        return Task.CompletedTask;
    }
}

public static class TestJson
{
    public static readonly System.Text.Json.JsonSerializerOptions Options = Nexus.Application.Common.Json.Options;
}
