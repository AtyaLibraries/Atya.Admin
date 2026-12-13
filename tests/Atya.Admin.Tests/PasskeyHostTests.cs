using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Tests;

/// <summary>Passkey behaviour that needs no database, so it also runs without Docker.</summary>
public sealed class PasskeyHostTests
{
    // Port 1 is never a PostgreSQL server; these tests never reach the database.
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DemoHostFactory CreateHost(Dictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Admin:Database:ApplyMigrationsOnStartup"] = "false",

            // The passkey challenge travels in a protected cookie, and the platform keeps the protection keys in the database.
            ["Admin:DataProtection:PersistKeysToDatabase"] = "false",
        };
        foreach ((string key, string? value) in extra ?? [])
        {
            settings[key] = value;
        }

        // Creation options look the user up (to exclude passkeys they already have); a stand-in user manager keeps that off the database.
        return new DemoHostFactory(UnreachableDatabase, settings, configureServices: services => services.AddScoped<UserManager<AdminUser>, NoDatabaseUserManager>());
    }

    [Fact]
    public async Task Request_options_without_an_email_are_webauthn_json_for_the_request_host()
    {
        await using DemoHostFactory factory = CreateHost();
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");

        HttpResponseMessage response = await client.PostAsJsonAsync(new Uri("/api/admin/auth/passkey/request-options", UriKind.Relative), new PasskeyRequestOptionsRequest(null), Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        using JsonDocument options = JsonDocument.Parse(body);
        options.RootElement.GetProperty("rpId").GetString().Should().Be("localhost");
        options.RootElement.GetProperty("challenge").GetString().Should().NotBeNullOrEmpty();
        options.RootElement.GetProperty("userVerification").GetString().Should().Be("required", "a passkey sign-in must be a full second factor on its own");
    }

    [Theory]
    [InlineData("\"not json at all\"")]
    [InlineData("{}")]
    [InlineData("{\"id\":1,\"response\":[]}")]
    public async Task Passkey_sign_in_with_a_malformed_credential_is_401_not_a_server_error(string credentialJson)
    {
        await using DemoHostFactory factory = CreateHost();
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        using var content = new StringContent("{\"credential\":" + credentialJson + "}", System.Text.Encoding.UTF8, "application/json");

        HttpResponseMessage response = await client.PostAsync(new Uri("/api/admin/auth/passkey/login", UriKind.Relative), content, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, await response.Content.ReadAsStringAsync(Ct));
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("The passkey could not be verified.");
    }

    [Theory]
    [InlineData("{\"id\":\"AAAA\",\"rawId\":\"AAAA\",\"type\":\"public-key\",\"response\":{\"clientDataJSON\":\"AAAA\",\"authenticatorData\":\"AAAA\",\"signature\":\"AAAA\"}}")]
    [InlineData("{\"id\":\"%%%\",\"rawId\":\"%%%\",\"type\":\"public-key\",\"response\":{}}")]
    [InlineData("{\"id\":1,\"response\":[]}")]
    public async Task Passkey_sign_in_with_a_forged_credential_after_request_options_is_refused(string credentialJson)
    {
        await using DemoHostFactory factory = CreateHost();
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(new Uri("/api/admin/auth/passkey/request-options", UriKind.Relative), new PasskeyRequestOptionsRequest(null), Ct)).EnsureSuccessStatusCode();
        using var content = new StringContent("{\"credential\":" + credentialJson + "}", System.Text.Encoding.UTF8, "application/json");

        HttpResponseMessage response = await client.PostAsync(new Uri("/api/admin/auth/passkey/login", UriKind.Relative), content, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, await response.Content.ReadAsStringAsync(Ct));
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("The passkey could not be verified.");
    }

    [Fact]
    public async Task Creation_options_use_the_request_host_as_relying_party_and_require_user_verification()
    {
        await using DemoHostFactory factory = CreateHost();
        factory.CreateClient().Dispose();

        using JsonDocument options = JsonDocument.Parse(await CreationOptionsJsonAsync(factory, "admin.example.test"));

        JsonElement root = options.RootElement;
        root.GetProperty("rp").GetProperty("id").GetString().Should().Be("admin.example.test");
        root.GetProperty("rp").GetProperty("name").GetString().Should().Be("Atya Admin");
        root.GetProperty("challenge").GetString().Should().NotBeNullOrEmpty();
        root.GetProperty("user").GetProperty("name").GetString().Should().Be("a@b.test");
        root.GetProperty("user").GetProperty("displayName").GetString().Should().Be("A B");
        root.GetProperty("authenticatorSelection").GetProperty("userVerification").GetString().Should().Be("required");
    }

    [Fact]
    public async Task Creation_options_use_the_configured_server_name_as_relying_party()
    {
        await using DemoHostFactory factory = CreateHost(new Dictionary<string, string?> { ["Admin:Security:Passkeys:ServerName"] = "example.test" });
        factory.CreateClient().Dispose();

        using JsonDocument options = JsonDocument.Parse(await CreationOptionsJsonAsync(factory, "admin.example.test"));

        options.RootElement.GetProperty("rp").GetProperty("id").GetString().Should().Be("example.test");
    }

    private static async Task<string> CreationOptionsJsonAsync(DemoHostFactory factory, string host)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IPasskeyHandler<AdminUser> handler = scope.ServiceProvider.GetRequiredService<IPasskeyHandler<AdminUser>>();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString(host);
        PasskeyCreationOptionsResult result = await handler.MakeCreationOptionsAsync(new PasskeyUserEntity { Id = Guid.NewGuid().ToString(), Name = "a@b.test", DisplayName = "A B" }, http);
        return result.CreationOptionsJson;
    }

    /// <summary>A user manager that knows one fixed user and no passkeys, and never touches the database.</summary>
    private sealed class NoDatabaseUserManager(
        IUserStore<AdminUser> store,
        IOptions<IdentityOptions> options,
        IPasswordHasher<AdminUser> hasher,
        IEnumerable<IUserValidator<AdminUser>> userValidators,
        IEnumerable<IPasswordValidator<AdminUser>> passwordValidators,
        ILookupNormalizer normalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<AdminUser>> logger)
        : UserManager<AdminUser>(store, options, hasher, userValidators, passwordValidators, normalizer, errors, services, logger)
    {
        public override Task<AdminUser?> FindByIdAsync(string userId) =>
            Task.FromResult<AdminUser?>(new AdminUser { Id = Guid.Parse(userId), UserName = "a@b.test", Email = "a@b.test" });

        public override Task<AdminUser?> FindByPasskeyIdAsync(byte[] credentialId) =>
            Task.FromResult<AdminUser?>(null);

        public override Task<IList<UserPasskeyInfo>> GetPasskeysAsync(AdminUser user) =>
            Task.FromResult<IList<UserPasskeyInfo>>([]);
    }
}
