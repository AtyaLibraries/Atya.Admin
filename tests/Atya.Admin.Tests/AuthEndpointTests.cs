using System.Net;
using System.Net.Http.Json;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class AuthEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string AdminPassword = "correct-horse-battery";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri Logout = new("/api/admin/auth/logout", UriKind.Relative);
    private static readonly Uri Me = new("/api/admin/auth/me", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anonymous_requests_to_the_admin_api_are_rejected_with_401()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = CreateClient(factory);

        HttpResponseMessage response = await client.GetAsync(Me, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Bootstrap_admin_can_sign_in_read_the_session_and_sign_out()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = CreateClient(factory);

        HttpResponseMessage login = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, AdminPassword), Ct);
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        login.Headers.GetValues("Set-Cookie").Should().Contain(c =>
            c.StartsWith(AdminServiceCollectionExtensions.SessionCookieName, StringComparison.Ordinal)
            && c.Contains("httponly", StringComparison.OrdinalIgnoreCase)
            && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));

        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);
        me!.Email.Should().Be(AdminEmail);
        me.DisplayName.Should().Be("Test Admin");

        (await client.PostAsync(Logout, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_same_answer()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = CreateClient(factory);

        HttpResponseMessage wrongPassword = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, "wrong-password-123"), Ct);
        HttpResponseMessage unknownEmail = await client.PostAsJsonAsync(Login, new LoginRequest("nobody@example.test", "whatever-123456"), Ct);

        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unknownEmail.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        // Same problem fields; only the per-request traceId may differ.
        ProblemFields? a = await wrongPassword.Content.ReadFromJsonAsync<ProblemFields>(Ct);
        ProblemFields? b = await unknownEmail.Content.ReadFromJsonAsync<ProblemFields>(Ct);
        a.Should().Be(b);
        a!.Detail.Should().Be("Invalid email or password.");
    }

    private sealed record ProblemFields(string? Type, string? Title, int? Status, string? Detail);

    [Fact]
    public async Task Account_locks_after_five_failed_attempts()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = CreateClient(factory);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, "wrong-password-123"), Ct);
        }

        HttpResponseMessage response = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, AdminPassword), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("locked");
    }

    [Fact]
    public async Task Empty_credentials_return_field_errors()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = CreateClient(factory);

        HttpResponseMessage response = await client.PostAsJsonAsync(Login, new LoginRequest("", ""), Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain("\"email\"").And.Contain("\"password\"");
    }

    [Fact]
    public async Task State_changing_requests_without_the_admin_header_are_rejected()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = factory.CreateClient(); // no X-Atya-Admin header

        HttpResponseMessage response = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, AdminPassword), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Headers.Contains("Set-Cookie").Should().BeFalse();
    }

    [Fact]
    public async Task Bootstrap_creates_the_first_admin_only_once_and_stores_it_in_the_identity_schema()
    {
        string connectionString = await postgres.CreateDatabaseAsync();

        await using (DemoHostFactory first = CreateHost(connectionString))
        {
            first.CreateClient().Dispose();
        }

        await using DemoHostFactory second = CreateHost(connectionString, email: "other@example.test");
        second.CreateClient().Dispose();

        using IServiceScope scope = second.Services.CreateScope();
        AdminIdentityDbContext db = scope.ServiceProvider.GetRequiredService<AdminIdentityDbContext>();
        List<string?> emails = await db.Users.Select(u => u.Email).ToListAsync(Ct);
        string? schema = db.Model.FindEntityType(typeof(AdminUser))!.GetSchema();

        emails.Should().ContainSingle().Which.Should().Be(AdminEmail);
        schema.Should().Be("identity");
    }

    private async Task<DemoHostFactory> CreateHostAsync() => CreateHost(await postgres.CreateDatabaseAsync());

    private static DemoHostFactory CreateHost(string connectionString, string email = AdminEmail) =>
        new(connectionString, new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = email,
            ["Admin:Bootstrap:Password"] = AdminPassword,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
        });

    private static HttpClient CreateClient(DemoHostFactory factory)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        return client;
    }
}
