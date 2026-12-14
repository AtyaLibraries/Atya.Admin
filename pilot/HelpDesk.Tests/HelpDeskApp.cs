using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(HelpDesk.Tests.HelpDeskApp))]
// One app, one database and one "Answer within" setting: the tests take turns.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace HelpDesk.Tests;

/// <summary>The help desk on a fresh PostgreSQL database, with a fake email sender.</summary>
public sealed class HelpDeskApp : IAsyncLifetime
{
    public const string PublicBaseUrl = "https://helpdesk.test";

    private const string AdminEmailAddress = "admin@helpdesk.test";
    private readonly string _password = $"Pw-{Guid.NewGuid():N}";
    private PostgreSqlContainer? _container;
    private WebApplicationFactory<Program>? _factory;
    private string? _connectionString;
    private string? _skipReason;

    internal CapturingEmailSender Emails { get; } = new();

    internal WebApplicationFactory<Program> Factory
    {
        get
        {
            Assert.SkipWhen(_skipReason is not null, _skipReason ?? string.Empty);
            return _factory!;
        }
    }

    internal string ConnectionString => _connectionString!;

    public async ValueTask InitializeAsync()
    {
        // An existing server (no database in the string), or else a container.
        string? server = Environment.GetEnvironmentVariable("HELPDESK_TEST_POSTGRES");
        if (string.IsNullOrEmpty(server))
        {
            try
            {
                _container = new PostgreSqlBuilder("postgres:17").Build();
                await _container.StartAsync();
                server = _container.GetConnectionString();
            }
            catch (Exception exception) when (Environment.GetEnvironmentVariable("CI") is null)
            {
                _skipReason = $"PostgreSQL needs Docker: {exception.Message}";
                return;
            }
        }

        // A database of our own: the app creates it, with all its schemas, at startup.
        _connectionString = new NpgsqlConnectionStringBuilder(server) { Database = $"helpdesk_test_{Guid.NewGuid():N}" }.ConnectionString;
        _factory = CreateHost(Emails);
    }

    /// <summary>A host on the same database. Without <paramref name="sender"/> the platform's own email sender stays.</summary>
    internal WebApplicationFactory<Program> CreateHost(IAdminEmailSender? sender) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Admin", _connectionString);
            builder.UseSetting("Admin:Bootstrap:Email", AdminEmailAddress);
            builder.UseSetting("Admin:Bootstrap:Password", _password);
            builder.UseSetting("Admin:PublicBaseUrl", PublicBaseUrl);
            builder.UseSetting("Admin:Email:Smtp:Host", "");
            // Every test signs in from the same address.
            builder.UseSetting("Admin:Security:LoginRateLimit:PermitLimit", "1000");
            if (sender is not null)
            {
                builder.ConfigureTestServices(services => services.AddSingleton(sender));
            }
        });

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    internal Task<HttpClient> SignInAsAdminAsync() => SignInAsync(Factory, AdminEmailAddress, _password);

    internal Task<HttpClient> SignInAsAdminAsync(WebApplicationFactory<Program> host) => SignInAsync(host, AdminEmailAddress, _password);

    /// <summary>A new user whose one role holds admin.access and <paramref name="permissions"/>.</summary>
    internal async Task<TestUser> CreateUserAsync(params string[] permissions)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        string unique = Guid.NewGuid().ToString("N")[..12];

        AdminRole role = new() { Name = $"role-{unique}" };
        Ensure(await roles.CreateAsync(role));
        foreach (string permission in permissions.Prepend(AdminPermissions.AdminAccess))
        {
            Ensure(await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission)));
        }

        string email = $"user-{unique}@helpdesk.test";
        string password = $"Pw-{Guid.NewGuid():N}";
        AdminUser user = new()
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = $"User {unique}",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Ensure(await users.CreateAsync(user, password));
        Ensure(await users.AddToRoleAsync(user, role.Name));
        return new TestUser(user.Id, email, user.DisplayName, await SignInAsync(Factory, email, password));
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> host, string email, string password)
    {
        HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/admin/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static void Ensure(IdentityResult result) =>
        Assert.True(result.Succeeded, string.Join(" ", result.Errors.Select(e => e.Description)));
}

internal sealed record TestUser(Guid Id, string Email, string Name, HttpClient Client);

/// <summary>Records what would be sent. It replaces the real sender, so it does not check templates or values.</summary>
internal sealed class CapturingEmailSender : IAdminEmailSender
{
    private readonly ConcurrentQueue<AdminEmail> _sent = new();

    public bool IsEnabled => true;

    public IReadOnlyList<AdminEmail> To(string address) =>
        [.. _sent.Where(e => e.To == address && e.Template == "helpdesk.ticket-assigned")];

    public ValueTask SendAsync(AdminEmail email, CancellationToken cancellationToken = default)
    {
        _sent.Enqueue(email);
        return ValueTask.CompletedTask;
    }
}
