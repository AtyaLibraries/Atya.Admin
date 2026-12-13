using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using Npgsql;

namespace Atya.Admin.Tests;

/// <summary>
/// Two hosts on one database, as two servers of one app: who may fail or send a queued email, previews that open on either server,
/// and caches that catch up with the other server's writes. No mail server: a fake transport stands in for SMTP.
/// </summary>
[Collection(PostgresGroup.Name)]
public sealed class SeveralServersTests(PostgresFixture postgres)
{
    private const string AdminEmailAddress = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string Interrupted = "Interrupted by a restart.";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri ProductName = new($"/api/admin/settings/{EmailModule.ProductNameSetting}", UriKind.Relative);
    private static readonly Uri TestTemplate = new("/api/admin/email/templates/email.test", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_second_server_starting_does_not_fail_the_fresh_rows_of_the_first()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var smtp = new HeldTransport();
        await using DemoHostFactory a = Start(connectionString, smtp);
        await SendAsync(a, "one@example.test");
        await smtp.WaitForCallsAsync(1);

        await using DemoHostFactory b = Start(connectionString, new HeldTransport());

        (await b.Services.GetRequiredService<EmailRecovery>().RecoverAsync(Ct)).Should().Be(0);
        (await RowAsync(connectionString, "one@example.test")).Status.Should().Be("queued");
        smtp.Release();
        await WaitForStatusAsync(connectionString, "one@example.test", "sent");
    }

    [Fact]
    public async Task The_rows_of_a_stopped_server_are_failed_once_its_heartbeat_is_stale()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var smtp = new HeldTransport();
        await using (DemoHostFactory a = Start(connectionString, smtp))
        {
            await SendAsync(a, "one@example.test");
            await smtp.WaitForCallsAsync(1);
        }

        var clock = new MovableClock();
        await using DemoHostFactory b = Start(connectionString, new HeldTransport(), clock, worker: false);
        EmailRecovery recovery = b.Services.GetRequiredService<EmailRecovery>();
        clock.Advance(TimeSpan.FromMinutes(1));
        (await recovery.RecoverAsync(Ct)).Should().Be(0, "a server may be silent for two minutes");

        clock.Advance(TimeSpan.FromMinutes(2));

        (await recovery.RecoverAsync(Ct)).Should().Be(1);
        (await RowAsync(connectionString, "one@example.test")).Should().Be(("failed", 0, (string?)Interrupted));
    }

    [Fact]
    public async Task A_heartbeat_keeps_the_rows_of_a_running_server_and_a_server_never_fails_its_own()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var clock = new MovableClock();
        var smtp = new HeldTransport();
        await using DemoHostFactory a = Start(connectionString, smtp, clock);
        await using DemoHostFactory b = Start(connectionString, new HeldTransport(), clock, worker: false);
        await SendAsync(a, "one@example.test");
        await smtp.WaitForCallsAsync(1);
        EmailRecovery own = a.Services.GetRequiredService<EmailRecovery>();
        EmailRecovery other = b.Services.GetRequiredService<EmailRecovery>();

        clock.Advance(TimeSpan.FromMinutes(10));
        (await own.RecoverAsync(Ct)).Should().Be(0, "a server never fails its own rows, however old");
        (await own.HeartbeatAsync(Ct)).Should().Be(1);
        (await other.RecoverAsync(Ct)).Should().Be(0, "the heartbeat is fresh");
        (await other.HeartbeatAsync(Ct)).Should().Be(0, "a heartbeat covers only a server's own rows");

        smtp.Release();
        await WaitForStatusAsync(connectionString, "one@example.test", "sent");
    }

    [Fact]
    public async Task The_worker_sends_heartbeats_and_sweeps_on_its_own()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var clock = new FastTimersClock();
        var smtp = new HeldTransport();
        await using DemoHostFactory a = Start(connectionString, smtp, clock);
        await SendAsync(a, "mine@example.test");
        await smtp.WaitForCallsAsync(1);
        await ExecuteAsync(
            connectionString,
            "INSERT INTO email.deliveries (template, to_address, status, attempts, created_at, owner, heartbeat_at) " +
            "VALUES ('email.test', 'gone@example.test', 'queued', 0, now() - interval '1 hour', 'gone', now() - interval '1 hour')");

        clock.Advance(TimeSpan.FromHours(1));

        await WaitForStatusAsync(connectionString, "gone@example.test", "failed");
        await WaitForAsync(
            async () => await ScalarAsync(connectionString, "SELECT count(*) FROM email.deliveries WHERE to_address = 'mine@example.test' AND heartbeat_at > now() + interval '30 minutes'") == 1,
            "the heartbeat of the running server moves with its clock");
    }

    [Fact]
    public async Task A_row_failed_by_a_sweep_is_never_sent()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var smtp = new HeldTransport();
        await using DemoHostFactory a = Start(connectionString, smtp);
        var clock = new MovableClock();
        await using DemoHostFactory b = Start(connectionString, new HeldTransport(), clock, worker: false);

        // Fill every sending slot, so that the last email is still waiting in the first server's memory.
        for (int i = 0; i < EmailDeliveryWorker.MaxConcurrent; i++)
        {
            await SendAsync(a, $"busy{i}@example.test");
        }

        await SendAsync(a, "waiting@example.test");
        await smtp.WaitForCallsAsync(EmailDeliveryWorker.MaxConcurrent);
        clock.Advance(TimeSpan.FromMinutes(3));
        (await b.Services.GetRequiredService<EmailRecovery>().RecoverAsync(Ct)).Should().Be(EmailDeliveryWorker.MaxConcurrent + 1);

        smtp.Release();
        await SendAsync(a, "after@example.test");
        await WaitForStatusAsync(connectionString, "after@example.test", "sent");
        await Task.Delay(1000, Ct);

        smtp.Recipients.Should().NotContain("waiting@example.test");
        (await RowAsync(connectionString, "waiting@example.test")).Should().Be(("failed", 0, (string?)Interrupted));
        await WaitForStatusAsync(connectionString, "busy0@example.test", "sent"); // it was already being sent: the log says what happened
    }

    [Fact]
    public async Task A_row_failed_between_two_attempts_is_not_queued_again()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var smtp = new HeldTransport(failures: 1);
        await using DemoHostFactory a = Start(connectionString, smtp);
        var clock = new MovableClock();
        await using DemoHostFactory b = Start(connectionString, new HeldTransport(), clock, worker: false);
        await SendAsync(a, "one@example.test");
        await smtp.WaitForCallsAsync(1);
        clock.Advance(TimeSpan.FromMinutes(3));
        (await b.Services.GetRequiredService<EmailRecovery>().RecoverAsync(Ct)).Should().Be(1);

        smtp.Release(); // the first attempt now fails
        await Task.Delay(1500, Ct);

        smtp.Recipients.Should().ContainSingle();
        (await RowAsync(connectionString, "one@example.test")).Should().Be(("failed", 0, (string?)Interrupted));
    }

    [Fact]
    public async Task A_preview_created_on_one_server_opens_on_the_other_for_its_user_only()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory a = Start(connectionString, new HeldTransport());
        await using DemoHostFactory b = Start(connectionString, new HeldTransport());
        using HttpClient onA = await SignInAsync(a);
        HttpResponseMessage created = await onA.PostAsJsonAsync(new Uri(TestTemplate + "/preview", UriKind.Relative), new { subject = "s", html = "<p>From A</p>", text = "t" }, Ct);
        TemplatePreviewResponse preview = (await created.Content.ReadFromJsonAsync<TemplatePreviewResponse>(Ct))!;
        var url = new Uri("/api/admin/email/templates/preview/" + preview.PreviewId, UriKind.Relative);

        using HttpClient onB = await SignInAsync(b);
        HttpResponseMessage document = await onB.GetAsync(url, Ct);

        document.StatusCode.Should().Be(HttpStatusCode.OK);
        document.Headers.CacheControl!.NoStore.Should().BeTrue();
        document.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("sandbox");
        (await document.Content.ReadAsStringAsync(Ct)).Should().Contain("From A");

        await CreateReaderAsync(b, "reader@example.test");
        using HttpClient reader = await SignInAsync(b, "reader@example.test");
        (await reader.GetAsync(url, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, "a preview is for its user only");
    }

    [Fact]
    public async Task A_server_sees_the_other_servers_settings_and_templates_after_the_refresh_time()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory a = Start(connectionString, new HeldTransport());
        var clock = new MovableClock();
        await using DemoHostFactory b = Start(connectionString, new HeldTransport(), clock);
        IAdminSettings settingsOfB = b.Services.GetRequiredService<IAdminSettings>();
        EmailTemplateStore templatesOfB = b.Services.GetRequiredService<EmailTemplateStore>();
        (await settingsOfB.GetAsync<string>(EmailModule.ProductNameSetting, Ct)).Should().Be("Atya Admin");
        (await templatesOfB.LoadAsync(Ct)).Should().BeEmpty();

        await ChangeThroughAsync(a);

        (await a.Services.GetRequiredService<IAdminSettings>().GetAsync<string>(EmailModule.ProductNameSetting, Ct)).Should().Be("Changed on A", "a write drops the local cache at once");
        (await a.Services.GetRequiredService<EmailTemplateStore>().LoadAsync(Ct)).Should().ContainKey("email.test");
        clock.Advance(TimeSpan.FromSeconds(29));
        (await settingsOfB.GetAsync<string>(EmailModule.ProductNameSetting, Ct)).Should().Be("Atya Admin", "the cached value is not yet 30 seconds old");
        (await templatesOfB.LoadAsync(Ct)).Should().BeEmpty();

        clock.Advance(TimeSpan.FromSeconds(2));

        (await settingsOfB.GetAsync<string>(EmailModule.ProductNameSetting, Ct)).Should().Be("Changed on A");
        (await templatesOfB.LoadAsync(Ct)).Should().ContainKey("email.test");
    }

    [Fact]
    public async Task With_a_refresh_time_of_zero_the_other_server_sees_a_change_at_once()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory a = Start(connectionString, new HeldTransport());
        await using DemoHostFactory b = Start(connectionString, new HeldTransport(), new MovableClock(), cacheRefreshSeconds: 0);
        IAdminSettings settingsOfB = b.Services.GetRequiredService<IAdminSettings>();
        EmailTemplateStore templatesOfB = b.Services.GetRequiredService<EmailTemplateStore>();
        (await settingsOfB.GetAsync<string>(EmailModule.ProductNameSetting, Ct)).Should().Be("Atya Admin");
        (await templatesOfB.LoadAsync(Ct)).Should().BeEmpty();

        await ChangeThroughAsync(a);

        (await settingsOfB.GetAsync<string>(EmailModule.ProductNameSetting, Ct)).Should().Be("Changed on A");
        (await templatesOfB.LoadAsync(Ct)).Should().ContainKey("email.test");
    }

    [Fact]
    public async Task A_negative_refresh_time_stops_the_startup()
    {
        string connectionString = await postgres.CreateDatabaseAsync();

        Action start = () => Start(connectionString, new HeldTransport(), cacheRefreshSeconds: -1);

        start.Should().Throw<OptionsValidationException>().WithMessage("*Admin:CacheRefreshSeconds*");
    }

    /// <summary>A started server. Without <paramref name="worker"/> it sweeps only at startup and when a test asks.</summary>
    private static DemoHostFactory Start(
        string connectionString,
        HeldTransport transport,
        TimeProvider? clock = null,
        bool worker = true,
        int? cacheRefreshSeconds = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmailAddress,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Email:Smtp:Host"] = "smtp.example.test",
        };
        if (cacheRefreshSeconds is { } seconds)
        {
            settings["Admin:CacheRefreshSeconds"] = seconds.ToString(CultureInfo.InvariantCulture);
        }

        var factory = new DemoHostFactory(connectionString, settings, configureServices: services =>
        {
            services.RemoveAll<EmailRetryPolicy>();
            services.AddSingleton(new EmailRetryPolicy(3, [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)]));
            services.RemoveAll<IEmailTransport>();
            services.AddSingleton<IEmailTransport>(transport);
            if (clock is not null)
            {
                services.AddSingleton(clock);
            }

            if (!worker)
            {
                services.Remove(services.Single(service => service.ServiceType == typeof(IHostedService) && service.ImplementationType == typeof(EmailDeliveryWorker)));
            }
        });
        factory.CreateClient().Dispose();
        return factory;
    }

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory, string email = AdminEmailAddress)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Creates a user who may read the Email module and nothing else.</summary>
    private static async Task CreateReaderAsync(DemoHostFactory factory, string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        var user = new AdminUser { UserName = email, Email = email, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
        var role = new AdminRole { Name = "email-readers" };
        (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
        await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, AdminPermissions.AdminAccess));
        await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, EmailModule.ReadPermission));
        await users.AddToRoleAsync(user, role.Name);
    }

    /// <summary>Changes the product name and customises the test email through the API of one server.</summary>
    private static async Task ChangeThroughAsync(DemoHostFactory factory)
    {
        using HttpClient admin = await SignInAsync(factory);
        (await admin.PutAsJsonAsync(ProductName, new { value = "Changed on A", version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.PutAsJsonAsync(TestTemplate, new { subject = "Changed", html = "<p>Changed</p>", text = "Changed", version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static ValueTask SendAsync(DemoHostFactory factory, string to) =>
        factory.Services.GetRequiredService<IAdminEmailSender>().SendAsync(new AdminEmail("email.test", to, null, new Dictionary<string, string>()), Ct);

    private static async Task<(string Status, int Attempts, string? LastError)> RowAsync(string connectionString, string to)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT status, attempts, last_error FROM email.deliveries WHERE to_address = @a", connection);
        command.Parameters.AddWithValue("a", to);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).Should().BeTrue($"a delivery to {to} exists");
        return (reader.GetString(0), reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private static Task WaitForStatusAsync(string connectionString, string to, string status) =>
        WaitForAsync(async () => (await RowAsync(connectionString, to)).Status == status, $"the delivery to {to} becomes '{status}'");

    /// <summary>Waits up to 30 seconds.</summary>
    private static async Task WaitForAsync(Func<Task<bool>> condition, string what)
    {
        for (int i = 0; i < 300; i++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        throw new Xunit.Sdk.XunitException($"Waited 30 seconds but not: {what}.");
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>An SMTP server that answers only once released; the first <c>failures</c> answers are errors.</summary>
    private sealed class HeldTransport(int failures = 0) : IEmailTransport
    {
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<string> recipients = new();
        private int remainingFailures = failures;

        public IReadOnlyList<string> Recipients => [.. recipients];

        public void Release() => released.TrySetResult();

        public Task WaitForCallsAsync(int count) =>
            WaitForAsync(() => Task.FromResult(recipients.Count >= count), $"{count} calls to the mail server");

        public async Task SendAsync(MimeMessage message, SmtpOptions options, CancellationToken cancellationToken)
        {
            recipients.Enqueue(message.To.Mailboxes.Single().Address);
            await released.Task.WaitAsync(cancellationToken);
            if (Interlocked.Decrement(ref remainingFailures) >= 0)
            {
                throw new IOException("Simulated SMTP failure.");
            }
        }
    }

    /// <summary>A movable clock whose timers run 500 times faster, so the worker's own loops can be watched.</summary>
    private sealed class FastTimersClock : TimeProvider
    {
        private TimeSpan offset;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + offset;

        public void Advance(TimeSpan by) => offset += by;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, Faster(dueTime), Faster(period));

        private static TimeSpan Faster(TimeSpan time) => time == Timeout.InfiniteTimeSpan ? time : time / 500;
    }
}
