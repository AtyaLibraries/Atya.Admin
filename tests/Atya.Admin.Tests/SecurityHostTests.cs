using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atya.Admin.Identity;

namespace Atya.Admin.Tests;

/// <summary>Security headers and the sign-in rate limit. They need no database, so they also run without Docker.</summary>
public sealed partial class SecurityHostTests
{
    // Port 1 is never a PostgreSQL server; these tests never reach the database.
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DemoHostFactory CreateHost() =>
        new(UnreachableDatabase, new Dictionary<string, string?> { ["Admin:Database:ApplyMigrationsOnStartup"] = "false" });

    // ---- Security headers -------------------------------------------------------------------------------------

    [Fact]
    public async Task Security_headers_are_sent_on_the_ui_page_a_static_asset_and_the_api_but_no_store_only_on_the_api()
    {
        await using DemoHostFactory factory = CreateHost();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage page = await client.GetAsync(new Uri("/admin/", UriKind.Relative), Ct);
        string html = await page.Content.ReadAsStringAsync(Ct);
        string assetPath = AssetPath().Match(html).Value;
        HttpResponseMessage asset = await client.GetAsync(new Uri(assetPath, UriKind.Relative), Ct);
        HttpResponseMessage api = await client.GetAsync(new Uri("/api/admin/auth/me", UriKind.Relative), Ct);

        page.StatusCode.Should().Be(HttpStatusCode.OK);
        asset.StatusCode.Should().Be(HttpStatusCode.OK, "the page must reference a built asset");
        api.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        foreach (HttpResponseMessage response in new[] { page, asset, api })
        {
            AssertSecurityHeaders(response);
        }

        page.Headers.CacheControl?.NoStore.Should().NotBe(true);
        asset.Headers.CacheControl?.NoStore.Should().NotBe(true);
        api.Headers.CacheControl!.NoStore.Should().BeTrue();
    }

    [Fact]
    public async Task Security_headers_are_not_added_outside_the_admin_paths()
    {
        await using DemoHostFactory factory = CreateHost();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        live.Headers.Contains("Content-Security-Policy").Should().BeFalse();
    }

    [Fact]
    public async Task The_built_ui_page_has_no_inline_script_or_style()
    {
        await using DemoHostFactory factory = CreateHost();
        using HttpClient client = factory.CreateClient();

        string html = await client.GetStringAsync(new Uri("/admin/", UriKind.Relative), Ct);

        InlineScriptOrStyle().Matches(html).Select(m => m.Value).Should().BeEmpty("the CSP allows only same-origin scripts and styles");
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        string where = response.RequestMessage!.RequestUri!.AbsolutePath;
        Header(response, "Content-Security-Policy").Should().Be(
            "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'",
            where);
        Header(response, "X-Content-Type-Options").Should().Be("nosniff", where);
        Header(response, "X-Frame-Options").Should().Be("DENY", where);
        Header(response, "Referrer-Policy").Should().Be("no-referrer", where);
        Header(response, "Permissions-Policy").Should().Be("camera=(), microphone=(), geolocation=(), payment=()", where);
        Header(response, "Cross-Origin-Opener-Policy").Should().Be("same-origin", where);
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out IEnumerable<string>? values) ? values.Single() : null;

    // ---- Sign-in rate limit -----------------------------------------------------------------------------------

    [Fact]
    public async Task Sign_in_is_limited_per_window_and_the_429_explains_when_to_retry()
    {
        await using var factory = new DemoHostFactory(UnreachableDatabase, new Dictionary<string, string?>
        {
            ["Admin:Database:ApplyMigrationsOnStartup"] = "false",
            ["Admin:Security:LoginRateLimit:PermitLimit"] = "3",
            ["Admin:Security:LoginRateLimit:WindowSeconds"] = "60",
        });
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            HttpResponseMessage failed = await client.PostAsJsonAsync(Login, new LoginRequest(null, null), Ct);
            failed.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"attempt {attempt} is within the limit and reaches the endpoint (which rejects the empty form)");
        }

        HttpResponseMessage limited = await client.PostAsJsonAsync(Login, new LoginRequest(null, null), Ct);

        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using JsonDocument body = JsonDocument.Parse(await limited.Content.ReadAsStringAsync(Ct));
        body.RootElement.GetProperty("detail").GetString().Should().Be("Too many sign-in attempts. Try again in a minute.");
        limited.Headers.RetryAfter!.Delta!.Value.TotalSeconds.Should().BeInRange(1, 60);
        Header(limited, "Content-Security-Policy").Should().NotBeNull("the limiter runs inside the header middleware");

        (await client.GetAsync(new Uri("/api/admin/auth/me", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "only sign-in is limited");
    }

    [Fact]
    public async Task The_two_factor_step_and_the_passkey_endpoints_share_the_sign_in_limit()
    {
        await using var factory = new DemoHostFactory(UnreachableDatabase, new Dictionary<string, string?>
        {
            ["Admin:Database:ApplyMigrationsOnStartup"] = "false",
            ["Admin:Security:LoginRateLimit:PermitLimit"] = "3",
            ["Admin:Security:LoginRateLimit:WindowSeconds"] = "60",
        });
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");

        // Empty bodies are rejected before any database access, which keeps this test independent of PostgreSQL.
        (await client.PostAsJsonAsync(Login, new LoginRequest(null, null), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync(new Uri("/api/admin/auth/login/two-factor", UriKind.Relative), new TwoFactorLoginRequest(null, null), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync(new Uri("/api/admin/auth/passkey/login", UriKind.Relative), new PasskeyLoginRequest(null), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        foreach (string path in new[] { "/api/admin/auth/login/two-factor", "/api/admin/auth/passkey/login", "/api/admin/auth/passkey/request-options", "/api/admin/auth/login" })
        {
            HttpResponseMessage limited = await client.PostAsJsonAsync(new Uri(path, UriKind.Relative), new { }, Ct);

            limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, $"{path} counts towards the same limit");
            limited.Headers.RetryAfter.Should().NotBeNull();
            using JsonDocument body = JsonDocument.Parse(await limited.Content.ReadAsStringAsync(Ct));
            body.RootElement.GetProperty("detail").GetString().Should().Be("Too many sign-in attempts. Try again in a minute.");
        }
    }

    [Fact]
    public async Task The_two_factor_step_is_limited_on_its_own_too()
    {
        await using var factory = new DemoHostFactory(UnreachableDatabase, new Dictionary<string, string?>
        {
            ["Admin:Database:ApplyMigrationsOnStartup"] = "false",
            ["Admin:Security:LoginRateLimit:PermitLimit"] = "2",
        });
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        var url = new Uri("/api/admin/auth/login/two-factor", UriKind.Relative);

        (await client.PostAsJsonAsync(url, new TwoFactorLoginRequest(null, null), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync(url, new TwoFactorLoginRequest(null, null), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await client.PostAsJsonAsync(url, new TwoFactorLoginRequest("123456", null), Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [GeneratedRegex(@"/admin/assets/[^""']+\.js")]
    private static partial Regex AssetPath();

    [GeneratedRegex(@"<script(?![^>]*\bsrc=)|<style|\sstyle=|\sonclick=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineScriptOrStyle();
}
