using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Nexus.Application.Auth;

namespace Nexus.IntegrationTests;

public sealed partial class AuthTests(NexusApiFactory factory) : IClassFixture<NexusApiFactory>
{
    [Fact]
    public async Task Wrong_password_is_401_and_right_password_signs_in()
    {
        var t = await factory.CreateTenantAsync("authok");

        var wrong = await factory.ClientFor(t).PostAsJsonAsync("/api/auth/login", new LoginRequest(t.OwnerEmail, "nope-nope-nope"));
        var right = await factory.ClientFor(t).PostAsJsonAsync("/api/auth/login", new LoginRequest(t.OwnerEmail.ToUpperInvariant(), t.Password));

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        right.EnsureSuccessStatusCode();
        var login = await right.Content.ReadFromJsonAsync<LoginResponse>(TestJson.Options);
        var me = await factory.ClientFor(t, login!.AccessToken).GetFromJsonAsync<MeResponse>("/api/auth/me", TestJson.Options);
        Assert.Equal(t.Id, me!.TenantId);
    }

    [Fact]
    public async Task A_user_cannot_sign_in_on_another_tenants_site()
    {
        var a = await factory.CreateTenantAsync("logina");
        var b = await factory.CreateTenantAsync("loginb");

        var response = await factory.ClientFor(b).PostAsJsonAsync("/api/auth/login", new LoginRequest(a.OwnerEmail, a.Password));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Hub_requires_a_token()
    {
        var t = await factory.CreateTenantAsync("notoken");

        var response = await factory.ClientFor(t).GetAsync("/api/hub/services");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Password_reset_works_once_and_ends_old_sessions()
    {
        var t = await factory.CreateTenantAsync("reset");
        var oldToken = await factory.LoginAsync(t);

        var request = await factory.ClientFor(t).PostAsJsonAsync("/api/auth/password-reset/request", new PasswordResetRequest(t.OwnerEmail));
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var email = Assert.Single(factory.Emails.Sent, e => e.To == t.OwnerEmail);
        Assert.Contains($"https://{t.Host}/hub/reset-password?token=", email.Text);
        var token = Uri.UnescapeDataString(TokenInLink().Match(email.Text).Groups[1].Value);

        var confirm = await factory.ClientFor(t).PostAsJsonAsync("/api/auth/password-reset/confirm", new PasswordResetConfirm(token, "a-brand-new-password"));
        var again = await factory.ClientFor(t).PostAsJsonAsync("/api/auth/password-reset/confirm", new PasswordResetConfirm(token, "another-new-password"));

        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.ClientFor(t, oldToken).GetAsync("/api/auth/me")).StatusCode);
        var login = await factory.ClientFor(t).PostAsJsonAsync("/api/auth/login", new LoginRequest(t.OwnerEmail, "a-brand-new-password"));
        login.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Reset_for_an_unknown_email_looks_the_same_and_sends_nothing()
    {
        var t = await factory.CreateTenantAsync("resetunknown");

        var response = await factory.ClientFor(t).PostAsJsonAsync("/api/auth/password-reset/request", new PasswordResetRequest("nobody@example.com"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.DoesNotContain(factory.Emails.Sent, e => e.To == "nobody@example.com");
    }

    [GeneratedRegex(@"token=([A-Za-z0-9_\-%]+)")]
    private static partial Regex TokenInLink();
}
