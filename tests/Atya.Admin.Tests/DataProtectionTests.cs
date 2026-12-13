using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Users;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using static Atya.Admin.Tests.ProductionTestSupport;

namespace Atya.Admin.Tests;

/// <summary>Where the Data Protection keys live and how they are encrypted (<c>Admin:DataProtection</c>, ADM0023).</summary>
[Collection(PostgresGroup.Name)]
public sealed class DataProtectionTests(PostgresFixture postgres) : IDisposable
{
    private const string CertificatePassword = "pfx-test-password-7319";

    private readonly string directory = Directory.CreateTempSubdirectory("atya-dp-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    // ---- shared keys ------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_session_and_an_invitation_link_from_one_server_work_on_another_and_after_a_restart()
    {
        string database = await postgres.CreateDatabaseAsync();
        var sender = new CapturingEmailSender();
        string cookie;
        InvitationCheckRequest invitation;

        await using (DemoHostFactory first = Host(database, sender: sender))
        {
            using HttpClient client = NewClient(first, cookies: false);
            HttpResponseMessage login = await LoginAsync(client);
            login.EnsureSuccessStatusCode();
            cookie = SessionCookie(login);

            using var invite = new HttpRequestMessage(HttpMethod.Post, Api("/users/invite"))
            {
                Content = JsonContent.Create(new InviteUserRequest("newbie@example.test", "Newbie", null)),
            };
            invite.Headers.Add("Cookie", cookie);
            (await client.SendAsync(invite, Ct)).StatusCode.Should().Be(HttpStatusCode.Created);
            (string user, string token) = CapturingEmailSender.Link(sender.Of("admin.invitation").Single());
            invitation = new InvitationCheckRequest(user, token);

            await using DemoHostFactory second = Host(database);
            await AssertWorksAsync(second, cookie, invitation);
        }

        await using DemoHostFactory restarted = Host(database);
        await AssertWorksAsync(restarted, cookie, invitation);

        (await KeysAsync(database)).Should().NotBeEmpty("the keys are in identity.data_protection_keys");
    }

    [Fact]
    public async Task With_PersistKeysToDatabase_off_the_platform_stores_no_keys()
    {
        string database = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = Host(database, Config(("Admin:DataProtection:PersistKeysToDatabase", "false")));
        using HttpClient client = NewClient(factory);

        (await LoginAsync(client)).EnsureSuccessStatusCode();

        (await KeysAsync(database)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_certificate_encrypts_the_stored_keys_and_every_server_with_it_can_read_them()
    {
        string database = await postgres.CreateDatabaseAsync();
        Dictionary<string, string?> certificate = Config(
            ("Admin:DataProtection:CertificatePath", CreatePfx(withPrivateKey: true)),
            ("Admin:DataProtection:CertificatePassword", CertificatePassword));
        string cookie;

        await using (DemoHostFactory first = Host(database, certificate))
        {
            using HttpClient client = NewClient(first, cookies: false);
            HttpResponseMessage login = await LoginAsync(client);
            login.EnsureSuccessStatusCode();
            cookie = SessionCookie(login);
        }

        (await KeysAsync(database)).Should().NotBeEmpty().And.AllSatisfy(xml =>
        {
            xml.Should().Contain("EncryptedKey");
            xml.Should().NotContain("<masterKey");
        });

        await using DemoHostFactory second = Host(database, certificate);
        using HttpClient other = NewClient(second, cookies: false);
        (await GetStatusAsync(other, Api("/auth/me"), ("Cookie", cookie))).Should().Be(HttpStatusCode.OK);
    }

    // The same round trip without a database: the configured encryptor, then the decryptor it names.
    [Fact]
    public void What_the_certificate_encrypts_it_can_also_decrypt_although_it_is_in_no_store()
    {
        using var factory = new DemoHostFactory(UnreachableDatabase, Config(
            ("Admin:Database:ApplyMigrationsOnStartup", "false"),
            ("Admin:DataProtection:CertificatePath", CreatePfx(withPrivateKey: true)),
            ("Admin:DataProtection:CertificatePassword", CertificatePassword)));
        using HttpClient client = factory.CreateClient();
        KeyManagementOptions keys = factory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        var secret = new XElement("secret", "do-not-store-me");

        EncryptedXmlInfo encrypted = keys.XmlEncryptor!.Encrypt(secret);
        var decryptor = (IXmlDecryptor)Activator.CreateInstance(encrypted.DecryptorType, factory.Services)!;

        encrypted.EncryptedElement.ToString().Should().Contain("EncryptedKey").And.NotContain("do-not-store-me");
        decryptor.Decrypt(encrypted.EncryptedElement).Value.Should().Be("do-not-store-me");
    }

    [Fact]
    public async Task A_certificate_from_the_store_is_found_by_its_thumbprint()
    {
        // Only where the user store is a throwaway folder (CI), not a developer's Windows certificate store.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the current user's certificate store.");
        string database = await postgres.CreateDatabaseAsync();
        using X509Certificate2 created = X509CertificateLoader.LoadPkcs12FromFile(CreatePfx(withPrivateKey: true), CertificatePassword, X509KeyStorageFlags.Exportable);
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        store.Add(created);
        try
        {
            await using DemoHostFactory factory = Host(database, Config(("Admin:DataProtection:CertificateThumbprint", created.Thumbprint)));
            using HttpClient client = NewClient(factory);

            (await LoginAsync(client)).EnsureSuccessStatusCode();

            (await KeysAsync(database)).Should().NotBeEmpty().And.AllSatisfy(xml => xml.Should().Contain("EncryptedKey"));
        }
        finally
        {
            store.Remove(created);
        }
    }

    // ---- ADM0023 ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("both", "*not both*")]
    [InlineData("missing-file", "*does not exist*")]
    [InlineData("wrong-password", "*could not be opened*")]
    [InlineData("no-private-key", "*no private key*")]
    [InlineData("unknown-thumbprint", "*No certificate with the thumbprint*")]
    public void ADM0023_stops_the_app_when_the_certificate_cannot_be_used(string problem, string message)
    {
        const string thumbprint = "0123456789ABCDEF0123456789ABCDEF01234567";
        (string? path, string? password, string? print) = problem switch
        {
            "both" => (CreatePfx(withPrivateKey: true), CertificatePassword, thumbprint),
            "missing-file" => (Path.Combine(directory, "none.pfx"), CertificatePassword, null),
            "wrong-password" => (CreatePfx(withPrivateKey: true), "not-the-password-4471", null),
            "no-private-key" => (CreatePfx(withPrivateKey: false), CertificatePassword, null),
            _ => ((string?)null, (string?)null, (string?)thumbprint),
        };
        using var factory = new DemoHostFactory(UnreachableDatabase, Config(
            ("Admin:Database:ApplyMigrationsOnStartup", "false"),
            ("Admin:DataProtection:CertificatePath", path),
            ("Admin:DataProtection:CertificatePassword", password),
            ("Admin:DataProtection:CertificateThumbprint", print)));

        Action start = () => factory.CreateClient();

        AdminConfigurationException error = start.Should().Throw<AdminConfigurationException>().WithMessage(message).Which;
        error.ErrorId.Should().Be(AdminErrorIds.InvalidDataProtectionCertificate);
        if (password is not null)
        {
            error.ToString().Should().NotContain(password);
        }
    }

    // ---- helpers ----------------------------------------------------------------------------------------------

    private static DemoHostFactory Host(string database, Dictionary<string, string?>? extra = null, CapturingEmailSender? sender = null)
    {
        Dictionary<string, string?> settings = Config(
            ("Admin:Bootstrap:Email", BootstrapEmail),
            ("Admin:Bootstrap:Password", BootstrapPassword),
            ("Admin:PublicBaseUrl", "https://admin.example.test"));
        foreach ((string key, string? value) in extra ?? [])
        {
            settings[key] = value;
        }

        return new DemoHostFactory(database, settings, configureServices: sender is null
            ? null
            : services =>
            {
                services.RemoveAll<IAdminEmailSender>();
                services.AddSingleton<IAdminEmailSender>(sender);
            });
    }

    private static async Task AssertWorksAsync(DemoHostFactory factory, string cookie, InvitationCheckRequest invitation)
    {
        using HttpClient client = NewClient(factory, cookies: false);
        (await GetStatusAsync(client, Api("/auth/me"), ("Cookie", cookie))).Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync(Api("/auth/invitation/check"), invitation, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static string SessionCookie(HttpResponseMessage login) =>
        login.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith(AdminServiceCollectionExtensions.SessionCookieName + "=", StringComparison.Ordinal))
            .Split(';')[0];

    private static async Task<List<string>> KeysAsync(string database)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT xml FROM identity.data_protection_keys", connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        var keys = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            keys.Add(reader.GetString(0));
        }

        return keys;
    }

    private string CreatePfx(bool withPrivateKey)
    {
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=atya-admin-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        byte[] pfx;
        if (withPrivateKey)
        {
            pfx = certificate.Export(X509ContentType.Pfx, CertificatePassword);
        }
        else
        {
            using X509Certificate2 publicOnly = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
            pfx = publicOnly.Export(X509ContentType.Pfx, CertificatePassword)!;
        }

        string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".pfx");
        File.WriteAllBytes(path, pfx);
        return path;
    }
}
