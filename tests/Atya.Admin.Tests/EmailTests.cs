using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;
using Npgsql;

namespace Atya.Admin.Tests;

/// <summary>
/// The Email module against a real PostgreSQL database and a real SMTP server (Mailpit); both start as containers and the tests skip without Docker.
/// Every test sends to its own unique address, so tests never see each other's mail.
/// </summary>
[Collection(PostgresGroup.Name)]
public sealed class EmailTests(PostgresFixture postgres, MailpitFixture mailpit) : IClassFixture<MailpitFixture>
{
    private const string AdminEmailAddress = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private const string ValuesTemplate = "test.values";
    private const string LinkSecret = "https://admin.example.test/accept?user=1&token=SECRET-TOKEN-9f3a7c&next=<b>";
    private const string CodeSecret = "CODE-8471-SECRET";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static readonly EmailTemplateDefinition ExtraTemplate = new(
        ValuesTemplate,
        "Values",
        "Your code {{code}}",
        "<p>Hello {{recipientName}} from {{productName}}</p><p><a href=\"{{link}}\">Open</a></p><p>{{code}}</p>",
        "Hello {{recipientName}} from {{productName}}\nOpen: {{link}}\nCode: {{code}}\n",
        ["link", "code"]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path = "") => new("/api/admin/email" + path, UriKind.Relative);

    private static string Unique() => $"{Guid.NewGuid():N}@example.test";

    [Fact]
    public async Task Startup_creates_the_email_schema_with_one_table_and_one_index()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        factory.CreateClient().Dispose();

        List<string> tables = await QueryStringsAsync(connectionString, "SELECT table_name FROM information_schema.tables WHERE table_schema = 'email' ORDER BY table_name");
        List<string> indexes = await QueryStringsAsync(connectionString, "SELECT indexname FROM pg_indexes WHERE schemaname = 'email' AND tablename = 'deliveries' AND indexname NOT LIKE 'PK_%' ORDER BY indexname");
        List<string> columns = await QueryStringsAsync(connectionString, "SELECT column_name || ':' || data_type FROM information_schema.columns WHERE table_schema = 'email' AND table_name = 'deliveries' ORDER BY ordinal_position");

        tables.Should().BeEquivalentTo("__ef_migrations_history", "deliveries", "template_overrides", "template_previews", "template_versions");
        indexes.Should().Equal("ix_deliveries_created_at", "ix_deliveries_queued");
        columns.Should().Equal(
            "id:bigint",
            "template:text",
            "to_address:text",
            "status:text",
            "attempts:integer",
            "last_error:text",
            "created_at:timestamp with time zone",
            "sent_at:timestamp with time zone",
            "trace_id:text",
            "heartbeat_at:timestamp with time zone",
            "owner:text");
    }

    [Fact]
    public async Task A_test_email_is_delivered_logged_as_sent_and_audited()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        string address = Unique();

        HttpResponseMessage response = await admin.PostAsJsonAsync(Url("/test"), new { to = address }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        long id = (await response.Content.ReadFromJsonAsync<TestEmailResponse>(Ct))!.DeliveryId;
        EmailDeliveryResponse delivery = await WaitForStatusAsync(connectionString, id, "sent");
        delivery.Template.Should().Be("email.test");
        delivery.ToAddress.Should().Be(address);
        delivery.Attempts.Should().Be(1);
        delivery.LastError.Should().BeNull();
        delivery.SentAt.Should().NotBeNull();
        delivery.SentAt!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));

        MailpitMessage mail = (await mailpit.WaitForMessagesAsync(address, 1, Ct)).Should().ContainSingle().Which;
        mail.Subject.Should().Be("Test email from Atya Admin");
        mail.From.Address.Should().Be("no-reply@localhost");
        mail.From.Name.Should().Be("Atya Admin");
        mail.Html.Should().Contain("Hello " + address).And.Contain("Atya Admin");
        mail.Text.Should().Contain("Hello " + address);

        AuditEntryResponse entry = (await admin.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(new Uri("/api/admin/audit?action=email.test", UriKind.Relative), Ct))!.Items.Should().ContainSingle().Which;
        entry.Outcome.Should().Be("succeeded");
        entry.StatusCode.Should().Be(202);
        entry.ModuleId.Should().Be("email");
        entry.TargetType.Should().Be("email");
        entry.TargetId.Should().Be(id.ToString(CultureInfo.InvariantCulture));
        entry.TargetLabel.Should().Be(address);
        entry.ActorEmail.Should().Be(AdminEmailAddress);

        EmailStatusResponse status = (await admin.GetFromJsonAsync<EmailStatusResponse>(Url("/status"), Ct))!;
        status.Should().Be(new EmailStatusResponse(true, true, true, "no-reply@localhost", "Atya Admin", mailpit.SmtpHost));
    }

    [Fact]
    public async Task Values_are_html_encoded_in_the_mail_and_never_stored_logged_or_returned()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        var logs = new LogCapture();
        await using DemoHostFactory factory = CreateHost(connectionString, configureServices: services => Configure(services, logs: logs));
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        IAdminEmailSender sender = factory.Services.GetRequiredService<IAdminEmailSender>();
        sender.IsEnabled.Should().BeTrue();
        string address = Unique();

        await sender.SendAsync(
            new AdminEmail(ValuesTemplate, address, "Sam <Lee>", new Dictionary<string, string> { ["link"] = LinkSecret, ["code"] = CodeSecret }),
            Ct);

        MailpitMessage mail = (await mailpit.WaitForMessagesAsync(address, 1, Ct)).Should().ContainSingle().Which;
        mail.Subject.Should().Be("Your code " + CodeSecret);
        mail.Html.Should().Contain("Hello Sam &lt;Lee&gt; from Atya Admin");
        mail.Html.Should().Contain("href=\"https://admin.example.test/accept?user=1&amp;token=SECRET-TOKEN-9f3a7c&amp;next=&lt;b&gt;\"");
        mail.Html.Should().Contain("<p>" + CodeSecret + "</p>");
        mail.Html.Should().NotContain("next=<b>");
        mail.Text.Should().Contain("Open: " + LinkSecret);
        mail.Text.Should().Contain("Code: " + CodeSecret);
        mail.To.Single().Name.Should().Be("Sam <Lee>");

        await WaitForRowsAsync(connectionString, "status = 'sent'", 1);
        await AssertNoSecretsAsync(connectionString, admin, logs);
    }

    [Fact]
    public async Task A_failed_delivery_retries_then_fails_and_its_error_holds_no_values()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var logs = new LogCapture();
        int closedPort = FreePort();
        await using DemoHostFactory factory = CreateHost(connectionString, smtpHost: "127.0.0.1", smtpPort: closedPort, configureServices: services => Configure(services, logs: logs));
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        IAdminEmailSender sender = factory.Services.GetRequiredService<IAdminEmailSender>();
        string address = Unique();

        await sender.SendAsync(
            new AdminEmail(ValuesTemplate, address, null, new Dictionary<string, string> { ["link"] = LinkSecret, ["code"] = CodeSecret }),
            Ct);

        EmailDeliveryResponse delivery = (await WaitForRowsAsync(connectionString, "status = 'failed'", 1)).Single();
        delivery.ToAddress.Should().Be(address);
        delivery.Attempts.Should().Be(3, "the policy allows three attempts");
        delivery.LastError.Should().NotBeNullOrWhiteSpace();
        delivery.SentAt.Should().BeNull();

        await AssertNoSecretsAsync(connectionString, admin, logs);
    }

    [Fact]
    public async Task A_delivery_that_fails_twice_and_then_works_is_sent_on_the_third_attempt()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        var transport = new FlakyTransport(failures: 2);
        await using DemoHostFactory factory = CreateHost(connectionString, configureServices: services => Configure(services, transport: transport));
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        string address = Unique();

        HttpResponseMessage response = await admin.PostAsJsonAsync(Url("/test"), new { to = address }, Ct);
        long id = (await response.Content.ReadFromJsonAsync<TestEmailResponse>(Ct))!.DeliveryId;

        EmailDeliveryResponse delivery = await WaitForStatusAsync(connectionString, id, "sent");
        delivery.Attempts.Should().Be(3);
        delivery.LastError.Should().BeNull("a successful delivery clears the last error");
        (await mailpit.WaitForMessagesAsync(address, 1, Ct)).Should().ContainSingle();
        transport.Calls.Should().Be(3);
    }

    [Fact]
    public async Task Many_emails_are_all_delivered_once()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        factory.CreateClient().Dispose();
        IAdminEmailSender sender = factory.Services.GetRequiredService<IAdminEmailSender>();
        string[] addresses = Enumerable.Range(0, 8).Select(_ => Unique()).ToArray();

        foreach (string address in addresses)
        {
            await sender.SendAsync(new AdminEmail("email.test", address, null, new Dictionary<string, string>()), Ct);
        }

        await WaitForRowsAsync(connectionString, "status = 'sent'", addresses.Length);
        foreach (string address in addresses)
        {
            (await mailpit.WaitForMessagesAsync(address, 1, Ct)).Should().ContainSingle();
        }

        (await CountAsync(connectionString, "attempts = 1")).Should().Be(addresses.Length);
    }

    [Fact]
    public async Task Without_an_smtp_host_the_email_is_logged_as_skipped()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        string address = Unique();

        EmailStatusResponse status = (await admin.GetFromJsonAsync<EmailStatusResponse>(Url("/status"), Ct))!;
        status.Should().Be(new EmailStatusResponse(false, false, true, "no-reply@localhost", "Atya Admin", null));
        factory.Services.GetRequiredService<IAdminEmailSender>().IsEnabled.Should().BeFalse();

        HttpResponseMessage response = await admin.PostAsJsonAsync(Url("/test"), new { to = address }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        EmailDeliveryResponse delivery = (await GetPageAsync(admin, "?search=" + Uri.EscapeDataString(address))).Items.Should().ContainSingle().Which;
        delivery.Status.Should().Be("skipped");
        delivery.Attempts.Should().Be(0);
        delivery.LastError.Should().Contain("not configured");
        delivery.SentAt.Should().BeNull();
    }

    [Fact]
    public async Task With_delivery_switched_off_the_email_is_logged_as_skipped_and_not_sent()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        string address = Unique();

        HttpResponseMessage save = await admin.PutAsJsonAsync(new Uri($"/api/admin/settings/{EmailModule.DeliveryEnabledSetting}", UriKind.Relative), new { value = false, version = 0 }, Ct);
        save.StatusCode.Should().Be(HttpStatusCode.OK);
        EmailStatusResponse status = (await admin.GetFromJsonAsync<EmailStatusResponse>(Url("/status"), Ct))!;
        status.Should().Be(new EmailStatusResponse(false, true, false, "no-reply@localhost", "Atya Admin", mailpit.SmtpHost));

        (await admin.PostAsJsonAsync(Url("/test"), new { to = address }, Ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        EmailDeliveryResponse delivery = (await GetPageAsync(admin, "?search=" + Uri.EscapeDataString(address))).Items.Should().ContainSingle().Which;
        delivery.Status.Should().Be("skipped");
        delivery.Attempts.Should().Be(0);
        delivery.LastError.Should().Contain("switched off");
        await Task.Delay(750, Ct);
        (await mailpit.MessagesToAsync(address, Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task Rows_a_stopped_server_left_queued_become_failed_as_interrupted_at_startup()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using (DemoHostFactory first = CreateHost(connectionString, smtp: false))
        {
            first.CreateClient().Dispose(); // creates the schema
            await ExecuteAsync(
                connectionString,
                """
                INSERT INTO email.deliveries (template, to_address, status, attempts, last_error, created_at, sent_at)
                VALUES ('email.test', 'queued-a@example.test', 'queued', 0, NULL, now() - interval '1 hour', NULL),
                       ('email.test', 'queued-b@example.test', 'queued', 1, 'Some earlier error.', now() - interval '5 minutes', NULL),
                       ('email.test', 'sent@example.test', 'sent', 1, NULL, now() - interval '1 hour', now() - interval '1 hour'),
                       ('email.test', 'failed@example.test', 'failed', 3, 'Earlier failure.', now() - interval '1 hour', NULL),
                       ('email.test', 'skipped@example.test', 'skipped', 0, 'Skipped.', now() - interval '1 hour', NULL);
                INSERT INTO email.deliveries (template, to_address, status, attempts, created_at, owner, heartbeat_at)
                VALUES ('email.test', 'stopped-server@example.test', 'queued', 0, now() - interval '1 hour', 'stopped', now() - interval '3 minutes'),
                       ('email.test', 'running-server@example.test', 'queued', 0, now() - interval '1 hour', 'running', now())
                """);
        }

        await using DemoHostFactory second = CreateHost(connectionString, smtp: false);
        second.CreateClient().Dispose(); // startup sweeps

        (await RowsAsync(connectionString)).Select(r => (r.ToAddress, r.Status, r.LastError)).Should().BeEquivalentTo(
        [
            ("queued-a@example.test", "failed", (string?)"Interrupted by a restart."),
            ("queued-b@example.test", "failed", (string?)"Interrupted by a restart."),
            ("sent@example.test", "sent", (string?)null),
            ("failed@example.test", "failed", (string?)"Earlier failure."),
            ("skipped@example.test", "skipped", (string?)"Skipped."),
            ("stopped-server@example.test", "failed", (string?)"Interrupted by a restart."),
            ("running-server@example.test", "queued", (string?)null),
        ]);
    }

    [Fact]
    public async Task Rows_queued_by_the_running_process_are_not_touched_by_recovery()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        var clock = new MovableClock();
        await using DemoHostFactory factory = CreateHost(connectionString, configureServices: services =>
        {
            Configure(services);
            services.AddSingleton<TimeProvider>(clock);
        });
        factory.CreateClient().Dispose();
        EmailRecovery recovery = factory.Services.GetRequiredService<EmailRecovery>();
        string address = Unique();
        await factory.Services.GetRequiredService<IAdminEmailSender>().SendAsync(new AdminEmail("email.test", address, null, new Dictionary<string, string>()), Ct);

        clock.Advance(TimeSpan.FromMinutes(10)); // older than any stale limit

        (await recovery.RecoverAsync(Ct)).Should().Be(0);

        await WaitForRowsAsync(connectionString, "status = 'sent'", 1);
        (await CountAsync(connectionString, "status = 'failed'")).Should().Be(0);
    }

    [Fact]
    public async Task Retention_deletes_rows_older_than_the_setting_using_the_time_provider()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        IAdminSettings settings = factory.Services.GetRequiredService<IAdminSettings>();
        (await settings.GetAsync<long>(EmailModule.RetentionDaysSetting, Ct)).Should().Be(30);
        foreach (int age in new[] { 400, 40, 10, 1 })
        {
            await InsertAsync(connectionString, "email.test", $"age{age}@example.test", "sent", now.AddDays(-age));
        }

        var service = new EmailRetentionService(factory.Services.GetRequiredService<IServiceScopeFactory>(), settings, new FixedTimeProvider(now), factory.Services.GetRequiredService<ILogger<EmailRetentionService>>());

        (await service.PurgeAsync(Ct)).Should().Be(2, "only the rows older than the default 30 days go");
        (await AddressesAsync(connectionString)).Should().BeEquivalentTo("age10@example.test", "age1@example.test");

        HttpResponseMessage save = await admin.PutAsJsonAsync(new Uri($"/api/admin/settings/{EmailModule.RetentionDaysSetting}", UriKind.Relative), new { value = 5, version = 0 }, Ct);
        save.StatusCode.Should().Be(HttpStatusCode.OK);
        (await service.PurgeAsync(Ct)).Should().Be(1);
        (await AddressesAsync(connectionString)).Should().BeEquivalentTo("age1@example.test");

        var later = new EmailRetentionService(factory.Services.GetRequiredService<IServiceScopeFactory>(), settings, new FixedTimeProvider(now.AddDays(7)), factory.Services.GetRequiredService<ILogger<EmailRetentionService>>());
        (await later.PurgeAsync(Ct)).Should().Be(1);
        (await AddressesAsync(connectionString)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_worker_and_the_retention_service_are_hosted_and_the_settings_have_their_limits()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);

        IHostedService[] hosted = factory.Services.GetServices<IHostedService>().ToArray();
        hosted.Should().Contain(s => s is EmailDeliveryWorker).And.Contain(s => s is EmailRetentionService);

        Uri retention = new($"/api/admin/settings/{EmailModule.RetentionDaysSetting}", UriKind.Relative);
        (await admin.PutAsJsonAsync(retention, new { value = 0, version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync(retention, new { value = 3651, version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync(retention, new { value = 3650, version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        IAdminSettings settings = factory.Services.GetRequiredService<IAdminSettings>();
        (await settings.GetAsync<string>(EmailModule.SenderAddressSetting, Ct)).Should().Be("no-reply@localhost");
        (await settings.GetAsync<string>(EmailModule.ProductNameSetting, Ct)).Should().Be("Atya Admin");
        (await settings.GetAsync<bool>(EmailModule.NewSignInAlertSetting, Ct)).Should().BeTrue();
        (await settings.GetAsync<bool>(EmailModule.PasskeyAlertSetting, Ct)).Should().BeTrue();
    }

    [Fact]
    public async Task Deliveries_are_listed_newest_first_with_paging_and_filters()
    {
        string connectionString = await postgres.CreateDatabaseAsync();

        // No delivery worker: it sweeps queued rows in the background, and a run would fail the old 'queued' row inserted below.
        // The sweep after the migrations is awaited by host startup, so it is over before the rows exist.
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false, configureServices: services => services.Remove(
            services.Single(service => service.ServiceType == typeof(IHostedService) && service.ImplementationType == typeof(EmailDeliveryWorker))));
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await InsertAsync(connectionString, "email.test", "alice@example.test", "sent", now.AddHours(-6));
        await InsertAsync(connectionString, "email.test", "bob@example.test", "failed", now.AddHours(-5), attempts: 3, error: "Connection refused.");
        await InsertAsync(connectionString, "test.other", "alice@example.test", "skipped", now.AddHours(-4));
        await InsertAsync(connectionString, "email.test", "carol@example.test", "queued", now.AddHours(-3));
        await InsertAsync(connectionString, "test.other", "dave_x@example.test", "sent", now.AddHours(-2));
        for (int i = 1; i <= 25; i++)
        {
            await InsertAsync(connectionString, "email.test", $"bulk{i}@example.test", "sent", now.AddMinutes(-i));
        }

        AdminPagedResult<EmailDeliveryResponse> all = await GetPageAsync(admin, string.Empty);
        all.PageNumber.Should().Be(1);
        all.PageSize.Should().Be(50);
        all.TotalCount.Should().Be(30);
        all.TotalPages.Should().Be(1);
        all.Items.Should().HaveCount(30);
        all.Items.Select(i => i.CreatedAt).Should().BeInDescendingOrder();
        all.Items[0].ToAddress.Should().Be("bulk1@example.test");
        all.Items[^1].ToAddress.Should().Be("alice@example.test");

        AdminPagedResult<EmailDeliveryResponse> third = await GetPageAsync(admin, "?page=3&pageSize=10");
        third.Items.Should().HaveCount(10);
        (third.PageNumber, third.PageSize, third.TotalCount, third.TotalPages).Should().Be((3, 10, 30, 3));
        third.Items[0].ToAddress.Should().Be("bulk21@example.test");
        (await GetPageAsync(admin, "?page=4&pageSize=10")).Items.Should().BeEmpty();

        EmailDeliveryResponse failed = (await GetPageAsync(admin, "?status=failed")).Items.Should().ContainSingle().Which;
        failed.ToAddress.Should().Be("bob@example.test");
        failed.Attempts.Should().Be(3);
        failed.LastError.Should().Be("Connection refused.");
        (await GetPageAsync(admin, "?status=sent")).TotalCount.Should().Be(27);
        (await GetPageAsync(admin, "?status=queued")).TotalCount.Should().Be(1);
        (await GetPageAsync(admin, "?status=skipped")).TotalCount.Should().Be(1);
        (await GetPageAsync(admin, "?template=test.other")).Items.Select(i => i.ToAddress).Should().Equal("dave_x@example.test", "alice@example.test");
        (await GetPageAsync(admin, "?template=test.other&status=sent")).Items.Should().ContainSingle().Which.ToAddress.Should().Be("dave_x@example.test");
        (await GetPageAsync(admin, "?search=ALICE")).TotalCount.Should().Be(2);
        (await GetPageAsync(admin, "?search=dave_x")).TotalCount.Should().Be(1);
        (await GetPageAsync(admin, "?search=_")).TotalCount.Should().Be(1, "an underscore is searched literally");
        (await GetPageAsync(admin, "?search=%25")).TotalCount.Should().Be(0, "a percent sign is searched literally");

        foreach (string query in new[] { "?page=0", "?pageSize=0", "?pageSize=201", "?status=bogus" })
        {
            (await admin.GetAsync(Url("/deliveries" + query), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, query);
        }

        (await ErrorFieldsAsync(admin, "/deliveries?pageSize=201")).Should().Equal("pageSize");
        (await ErrorFieldsAsync(admin, "/deliveries?status=bogus")).Should().Equal("status");
        (await GetPageAsync(admin, "?pageSize=200")).PageSize.Should().Be(200);

        using JsonDocument json = JsonDocument.Parse(await admin.GetStringAsync(Url("/deliveries?pageSize=1"), Ct));
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal("items", "pageNumber", "pageSize", "totalCount", "totalPages");
        json.RootElement.GetProperty("items")[0].EnumerateObject().Select(p => p.Name)
            .Should().Equal("id", "template", "toAddress", "status", "attempts", "lastError", "createdAt", "sentAt");
    }

    [Fact]
    public async Task Templates_and_status_never_reveal_credentials()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(
            connectionString,
            smtpHost: "smtp.example.test",
            smtpPort: 2525,
            extra: new Dictionary<string, string?> { ["Admin:Email:Smtp:UserName"] = "smtp-user-name-x", ["Admin:Email:Smtp:Password"] = "smtp-pass-secret-y" });
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);

        string statusJson = await admin.GetStringAsync(Url("/status"), Ct);
        using JsonDocument status = JsonDocument.Parse(statusJson);
        status.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal("enabled", "transportConfigured", "deliveryEnabled", "senderAddress", "senderName", "host");
        status.RootElement.GetProperty("host").GetString().Should().Be("smtp.example.test");
        statusJson.Should().NotContain("smtp-user-name-x").And.NotContain("smtp-pass-secret-y");

        string templatesJson = await admin.GetStringAsync(Url("/templates"), Ct);
        using JsonDocument templates = JsonDocument.Parse(templatesJson);
        JsonElement[] list = templates.RootElement.EnumerateArray().ToArray();
        JsonElement test = list.Single(t => t.GetProperty("key").GetString() == "email.test");
        test.EnumerateObject().Select(p => p.Name).Should().Equal("key", "moduleId", "displayName", "subject", "placeholders", "isCustomized", "version", "updatedAt", "updatedBy");
        test.GetProperty("isCustomized").GetBoolean().Should().BeFalse();
        test.GetProperty("moduleId").GetString().Should().Be("email");
        test.GetProperty("displayName").GetString().Should().Be("Test email");
        test.GetProperty("subject").GetString().Should().Be("Test email from {{productName}}");
        test.GetProperty("placeholders").GetArrayLength().Should().Be(0);
        JsonElement values = list.Single(t => t.GetProperty("key").GetString() == ValuesTemplate);
        values.GetProperty("moduleId").GetString().Should().Be("test");
        values.GetProperty("placeholders").EnumerateArray().Select(p => p.GetString()).Should().Equal("link", "code");
        templatesJson.Should().NotContain("<p>", "bodies are not part of the list");
    }

    [Fact]
    public async Task The_test_endpoint_refuses_missing_and_invalid_addresses_with_a_field_error()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);

        foreach (object body in new object[]
        {
            new { },
            new { to = (string?)null },
            new { to = string.Empty },
            new { to = "   " },
            new { to = "not-an-address" },
            new { to = "Sam <sam@example.test>" },
            new { to = new string('a', 250) + "@example.test" },
        })
        {
            HttpResponseMessage response = await admin.PostAsJsonAsync(Url("/test"), body, Ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
            using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            problem.RootElement.GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().Equal("to");
        }

        (await CountAsync(connectionString, "true")).Should().Be(0, "no delivery row is written for an invalid request");
    }

    [Fact]
    public async Task Every_email_endpoint_needs_its_permission()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        await CreateUserAsync(factory, "nobody@example.test", AdminPermissions.AdminAccess);
        await CreateUserAsync(factory, "reader@example.test", AdminPermissions.AdminAccess, EmailModule.ReadPermission);
        await CreateUserAsync(factory, "writer@example.test", AdminPermissions.AdminAccess, EmailModule.WritePermission);
        using HttpClient anonymous = factory.CreateClient();
        using HttpClient nobody = await SignInAsync(factory, "nobody@example.test");
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        using HttpClient writer = await SignInAsync(factory, "writer@example.test");
        string address = Unique();
        string[] reads = ["/status", "/deliveries", "/templates"];

        (await anonymous.GetAsync(Url("/status"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        foreach (string path in reads)
        {
            (await nobody.GetAsync(Url(path), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            (await reader.GetAsync(Url(path), Ct)).StatusCode.Should().Be(HttpStatusCode.OK, path);
            (await writer.GetAsync(Url(path), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }

        (await nobody.PostAsJsonAsync(Url("/test"), new { to = address }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PostAsJsonAsync(Url("/test"), new { to = address }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountAsync(connectionString, "true")).Should().Be(0, "forbidden requests send nothing");

        (await writer.PostAsJsonAsync(Url("/test"), new { to = address }, Ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await mailpit.WaitForMessagesAsync(address, 1, Ct)).Should().ContainSingle();
    }

    private void RequireMailpit() => Assert.SkipUnless(mailpit.IsAvailable, "Docker is not available; Mailpit integration test skipped.");

    /// <summary>Fails the test when a value of the values template shows up in the delivery log, an API answer, the audit log or the application log.</summary>
    private static async Task AssertNoSecretsAsync(string connectionString, HttpClient admin, LogCapture logs)
    {
        string[] secrets = [LinkSecret, CodeSecret, "SECRET-TOKEN-9f3a7c", "CODE-8471"];
        string deliveriesJson = await admin.GetStringAsync(Url("/deliveries?pageSize=200"), Ct);
        foreach (string secret in secrets)
        {
            (await CountMatchingAsync(connectionString, "email.deliveries", secret)).Should().Be(0, $"the delivery log must never hold '{secret}'");
            (await CountMatchingAsync(connectionString, "audit.audit_entries", secret)).Should().Be(0, $"the audit log must never hold '{secret}'");
            deliveriesJson.Should().NotContain(secret);
            logs.Lines.Should().NotContain(line => line.Contains(secret, StringComparison.Ordinal), $"logs must never hold '{secret}'");
        }
    }

    private static void Configure(IServiceCollection services, LogCapture? logs = null, IEmailTransport? transport = null)
    {
        // Fast retries: the production policy waits 1 s and 5 s.
        services.RemoveAll<EmailRetryPolicy>();
        services.AddSingleton(new EmailRetryPolicy(3, [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)]));

        if (logs is not null)
        {
            services.AddSingleton<ILoggerProvider>(logs);
        }

        if (transport is not null)
        {
            services.RemoveAll<IEmailTransport>();
            services.AddSingleton(transport);
        }

        // A template with values, declared next to the module's own: the manifest the sender and the API see includes it.
        ServiceDescriptor descriptor = services.Single(s => s.ServiceType == typeof(IAdminManifest));
        var inner = (IAdminManifest)descriptor.ImplementationInstance!;
        services.Replace(ServiceDescriptor.Singleton<IAdminManifest>(new ManifestWithTemplate(inner, ExtraTemplate)));
    }

    private DemoHostFactory CreateHost(
        string connectionString,
        bool smtp = true,
        string? smtpHost = null,
        int? smtpPort = null,
        IReadOnlyDictionary<string, string?>? extra = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmailAddress,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Email:Smtp:Host"] = null,
        };

        if (smtp)
        {
            settings["Admin:Email:Smtp:Host"] = smtpHost ?? mailpit.SmtpHost;
            settings["Admin:Email:Smtp:Port"] = (smtpPort ?? mailpit.SmtpPort).ToString(CultureInfo.InvariantCulture);
            settings["Admin:Email:Smtp:Security"] = "None";
        }

        foreach ((string key, string? value) in extra ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        return new DemoHostFactory(connectionString, settings, configureServices: configureServices ?? (services => Configure(services)));
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory, string email, string password = Password)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Creates a user with one role that holds exactly <paramref name="permissions"/>.</summary>
    private static async Task CreateUserAsync(DemoHostFactory factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser { UserName = email, Email = email, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
        (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
        foreach (string permission in permissions)
        {
            await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
        }

        await users.AddToRoleAsync(user, role.Name!);
    }

    private static async Task<AdminPagedResult<EmailDeliveryResponse>> GetPageAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<AdminPagedResult<EmailDeliveryResponse>>(Url("/deliveries" + query), Ct))!;

    private static async Task<string[]> ErrorFieldsAsync(HttpClient client, string path)
    {
        HttpResponseMessage response = await client.GetAsync(Url(path), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, path);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject().Select(p => p.Name).ToArray();
    }

    /// <summary>Waits (up to 30 s) until the row has the status, then returns it.</summary>
    private static async Task<EmailDeliveryResponse> WaitForStatusAsync(string connectionString, long id, string status)
    {
        for (int i = 0; i < 120; i++)
        {
            EmailDeliveryResponse? row = (await RowsAsync(connectionString)).SingleOrDefault(r => r.Id == id);
            if (row?.Status == status)
            {
                return row;
            }

            await Task.Delay(250, Ct);
        }

        throw new Xunit.Sdk.XunitException($"Delivery {id} did not reach status '{status}' within 30 seconds.");
    }

    /// <summary>Waits (up to 30 s) until at least <paramref name="count"/> rows match the SQL condition, then returns the matching rows.</summary>
    private static async Task<IReadOnlyList<EmailDeliveryResponse>> WaitForRowsAsync(string connectionString, string where, int count)
    {
        for (int i = 0; i < 120; i++)
        {
            if (await CountAsync(connectionString, where) >= count)
            {
                break;
            }

            await Task.Delay(250, Ct);
        }

        (await CountAsync(connectionString, where)).Should().BeGreaterThanOrEqualTo(count, $"rows where {where}");
        return await RowsAsync(connectionString, where);
    }

    private static async Task<List<EmailDeliveryResponse>> RowsAsync(string connectionString, string where = "true")
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"SELECT id, template, to_address, status, attempts, last_error, created_at, sent_at FROM email.deliveries WHERE {where} ORDER BY id", connection);
        var rows = new List<EmailDeliveryResponse>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(new EmailDeliveryResponse(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetFieldValue<DateTimeOffset>(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7)));
        }

        return rows;
    }

    private static async Task<string[]> AddressesAsync(string connectionString) =>
        (await RowsAsync(connectionString)).Select(r => r.ToAddress).ToArray();

    private static async Task InsertAsync(string connectionString, string template, string to, string status, DateTimeOffset createdAt, int attempts = 0, string? error = null)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "INSERT INTO email.deliveries (template, to_address, status, attempts, last_error, created_at) VALUES (@t, @a, @s, @n, @e, @c)",
            connection);
        command.Parameters.AddWithValue("t", template);
        command.Parameters.AddWithValue("a", to);
        command.Parameters.AddWithValue("s", status);
        command.Parameters.AddWithValue("n", attempts);
        command.Parameters.AddWithValue("e", (object?)error ?? DBNull.Value);
        command.Parameters.AddWithValue("c", createdAt.ToUniversalTime());
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> CountAsync(string connectionString, string where)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM email.deliveries WHERE {where}", connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>Counts rows of <paramref name="table"/> whose whole text (every column) contains <paramref name="text"/>.</summary>
    private static async Task<long> CountMatchingAsync(string connectionString, string table, string text)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table} t WHERE strpos(t::text, @p) > 0", connection);
        command.Parameters.AddWithValue("p", text);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<List<string>> QueryStringsAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        var values = new List<string>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Fails the first <c>failures</c> sends, then delivers through the real MailKit transport.</summary>
    private sealed class FlakyTransport(int failures) : IEmailTransport
    {
        private readonly MailKitEmailTransport real = new();
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public async Task SendAsync(MimeMessage message, SmtpOptions options, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) <= failures)
            {
                throw new IOException("Simulated SMTP failure.");
            }

            await real.SendAsync(message, options, cancellationToken);
        }
    }

    /// <summary>The host's manifest plus one more email template.</summary>
    private sealed class ManifestWithTemplate(IAdminManifest inner, EmailTemplateDefinition extra) : IAdminManifest
    {
        public string PlatformVersion => inner.PlatformVersion;

        public IReadOnlyList<AdminModuleInfo> Modules => inner.Modules;

        public IReadOnlyList<NavigationItem> Navigation => inner.Navigation;

        public IReadOnlyList<PermissionDefinition> Permissions => inner.Permissions;

        public IReadOnlyList<AdminSettingInfo> Settings => inner.Settings;

        public IReadOnlyList<AdminProfileFieldInfo> ProfileFields => inner.ProfileFields;

        public IReadOnlyList<AdminPageInfo> Pages => inner.Pages;

        public IReadOnlyList<AdminEmailTemplateInfo> EmailTemplates { get; } = [.. inner.EmailTemplates, new AdminEmailTemplateInfo("test", extra)];
    }

    /// <summary>Keeps every log line (message and exception) so tests can prove a value never reached the logs.</summary>
    private sealed class LogCapture : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CaptureLogger(this);

        public void Dispose()
        {
        }

        private sealed class CaptureLogger(LogCapture owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Lines.Enqueue(formatter(state, exception) + " " + exception);
        }
    }
}
