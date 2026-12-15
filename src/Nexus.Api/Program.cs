using System.Text.Json.Serialization;
using Hangfire;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Nexus.Api;
using Nexus.Api.Auth;
using Nexus.Api.Endpoints;
using Nexus.Api.Infrastructure;
using Nexus.Api.Tenancy;
using Nexus.Application.Abstractions;
using Nexus.Application.Auth;
using Nexus.Infrastructure;
using Nexus.Infrastructure.Jobs;
using Nexus.Infrastructure.Persistence;
using Nexus.Infrastructure.Seeding;
using Nexus.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Railway sets PORT.
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port)
{
    // "*" listens on IPv6 and IPv4: Railway's private network (web -> api) uses IPv6.
    builder.WebHost.UseUrls($"http://*:{port}");
}

builder.Services.AddInfrastructure(config, runJobServer: config.GetValue("Jobs:RunServer", true));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.Configure<JwtOptions>(config.GetSection(JwtOptions.Section));
builder.Services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
});

var jwt = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = JwtTokenIssuer.SigningKey(jwt),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = JwtRegisteredClaimNames.Email,
            RoleClaimType = NexusClaims.Role,
        };
        o.Events = new JwtBearerEvents
        {
            // A token stops working when the user is deactivated or changes password.
            OnTokenValidated = async ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<NexusDbContext>();
                var sub = ctx.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                var stamp = ctx.Principal?.FindFirst(NexusClaims.SecurityStamp)?.Value;
                var user = Guid.TryParse(sub, out var userId)
                    ? await db.TenantUsers.IgnoreQueryFilters().AsNoTracking()
                        .Where(u => u.Id == userId)
                        .Select(u => new { u.IsActive, u.SecurityStamp })
                        .SingleOrDefaultAsync(ctx.HttpContext.RequestAborted)
                    : null;
                if (user is null || !user.IsActive || user.SecurityStamp.ToString(System.Globalization.CultureInfo.InvariantCulture) != stamp)
                {
                    ctx.Fail("Session is no longer valid.");
                }
            },
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddNexusRateLimits();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.AddHealthChecks().AddNpgSql(sp => sp.GetRequiredService<NexusDbContext>().Database.GetConnectionString()!, name: "postgres");

builder.Services.AddCors(o => o.AddPolicy(DevMediaEndpoints.CorsPolicy, p => p
    .WithOrigins(config.GetSection("Cors:DevMediaOrigins").Get<string[]>() ?? ["http://localhost:3000"])
    .WithMethods("GET", "PUT")
    .AllowAnyHeader()));

builder.Services.AddOpenApi(o =>
{
    o.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Info = new OpenApiInfo { Title = "Nexus API", Version = "v1", Description = "Multi-tenant website and social posting platform." };
        doc.Components ??= new OpenApiComponents();
        doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        doc.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
        };
        return Task.CompletedTask;
    });
});

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Railway's proxy addresses are not fixed.
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseMiddleware<TenantMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapOpenApi();
app.MapHealthChecks("/health").AllowAnonymous();
app.MapPublicEndpoints();
app.MapAuthEndpoints();
app.MapHubEndpoints();
app.MapWebhookEndpoints();

if (app.Services.GetService<LocalMediaStorage>() is not null)
{
    app.MapDevMediaEndpoints();
}

if (app.Environment.IsDevelopment())
{
    app.MapHangfireDashboard("/hangfire");
}

await PrepareDatabaseAsync(app);

if (config.GetValue("Jobs:RunServer", true))
{
    app.Services.GetRequiredService<IRecurringJobManager>()
        .AddOrUpdate<PlatformJobs>(PlatformJobs.ReconcilePostsId, j => j.ReconcilePostsAsync(CancellationToken.None), "*/5 * * * *");
}

await app.RunAsync();

static async Task PrepareDatabaseAsync(WebApplication app)
{
    var config = app.Configuration;
    if (config.GetValue("Database:MigrateOnStartup", true))
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NexusDbContext>().Database.MigrateAsync();
    }

    if (config.GetValue("Seed:Enabled", false))
    {
        await app.Services.GetRequiredService<DataSeeder>().SeedAsync(CancellationToken.None);
    }
}

public partial class Program;
