using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Application.Site;
using Nexus.Domain.Site;
using Nexus.Infrastructure.Persistence;

namespace Nexus.IntegrationTests;

/// <summary>Scope doc risk "Data leaks between tenants": one tenant can never read or write another's data.</summary>
public sealed class TenantIsolationTests(NexusApiFactory factory) : IClassFixture<NexusApiFactory>
{
    [Fact]
    public async Task Hub_lists_only_the_signed_in_tenants_services()
    {
        var a = await factory.CreateTenantAsync("isola");
        var b = await factory.CreateTenantAsync("isolb");
        var tokenA = await factory.LoginAsync(a);
        var tokenB = await factory.LoginAsync(b);

        (await factory.ClientFor(a, tokenA).PostAsJsonAsync("/api/hub/services", new UpsertServiceRequest("A only", "", null, 1, true))).EnsureSuccessStatusCode();
        (await factory.ClientFor(b, tokenB).PostAsJsonAsync("/api/hub/services", new UpsertServiceRequest("B only", "", null, 1, true))).EnsureSuccessStatusCode();

        var listA = await factory.ClientFor(a, tokenA).GetFromJsonAsync<List<ServiceDto>>("/api/hub/services", TestJson.Options);
        Assert.Equal(["A only"], listA!.Select(s => s.Name));

        var site = await factory.ClientFor(b).GetFromJsonAsync<PublicSiteDto>("/api/public/site", TestJson.Options);
        Assert.Equal(["B only"], site!.Services.Select(s => s.Name));
    }

    [Fact]
    public async Task A_token_used_on_another_tenants_site_is_refused()
    {
        var a = await factory.CreateTenantAsync("crossa");
        var b = await factory.CreateTenantAsync("crossb");
        var tokenA = await factory.LoginAsync(a);

        var response = await factory.ClientFor(b, tokenA).GetAsync("/api/hub/services");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Another_tenants_service_cannot_be_updated_or_deleted_by_id()
    {
        var a = await factory.CreateTenantAsync("ida");
        var b = await factory.CreateTenantAsync("idb");
        var tokenA = await factory.LoginAsync(a);
        var tokenB = await factory.LoginAsync(b);
        var created = await (await factory.ClientFor(b, tokenB).PostAsJsonAsync("/api/hub/services", new UpsertServiceRequest("B's", "", null, 1, true)))
            .Content.ReadFromJsonAsync<ServiceDto>(TestJson.Options);

        var update = await factory.ClientFor(a, tokenA).PutAsJsonAsync($"/api/hub/services/{created!.Id}", new UpsertServiceRequest("hijack", "", null, 1, true));
        var delete = await factory.ClientFor(a, tokenA).DeleteAsync($"/api/hub/services/{created.Id}");

        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        var (scope, db) = factory.TenantDb(b.Id);
        using (scope)
        {
            Assert.Equal("B's", (await db.Services.SingleAsync(s => s.Id == created.Id)).Name);
        }
    }

    [Fact]
    public async Task Database_layer_refuses_writes_to_another_tenant_and_writes_without_a_tenant()
    {
        var a = await factory.CreateTenantAsync("dba");
        var b = await factory.CreateTenantAsync("dbb");

        var (scopeA, dbA) = factory.TenantDb(a.Id);
        using (scopeA)
        {
            dbA.Services.Add(new Service { Name = "stamped" });
            await dbA.SaveChangesAsync();
            Assert.Equal(a.Id, (await dbA.Services.SingleAsync(s => s.Name == "stamped")).TenantId);

            dbA.Services.Add(new Service { Name = "forged", TenantId = b.Id });
            await Assert.ThrowsAsync<InvalidOperationException>(() => dbA.SaveChangesAsync());
        }

        using var noTenant = factory.Services.CreateScope();
        var db = noTenant.ServiceProvider.GetRequiredService<NexusDbContext>();
        Assert.Empty(await db.Services.ToListAsync()); // fails closed: no tenant, no rows
        db.Services.Add(new Service { Name = "orphan" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Unknown_host_gets_404()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Tenant-Host", "nobody.nexus.test");

        var response = await client.GetAsync("/api/public/site");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
