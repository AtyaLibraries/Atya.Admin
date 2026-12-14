using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Atya.Admin.Tests;

/// <summary>Unit tests of the template editor's rules; no database.</summary>
public sealed class EmailTemplateRulesTests
{
    private static readonly EmailTemplateDefinition Declared = new(
        "orders.shipped",
        "Shipped",
        "Order {{number}}",
        "<p>{{number}} {{link}}</p>",
        "{{number}} {{link}}",
        ["number", "link"]);

    private const string GoodHtml = "<p>Hi {{recipientName}} {{number}} <a href=\"{{link}}\">Open</a></p>";

    private static Dictionary<string, string[]> Check(string? subject = "Order {{number}}", string? html = GoodHtml, string? text = "{{number}} {{link}}") =>
        EmailTemplateValidator.Validate(Declared, subject, html, text);

    [Fact]
    public void A_valid_draft_has_no_errors() => Check().Should().BeEmpty();

    [Fact]
    public void Required_parts_and_limits_are_checked()
    {
        Check(subject: "").Should().ContainKey("subject").WhoseValue.Should().Equal("Enter a subject.");
        Check(subject: "a\nb").Should().ContainKey("subject").WhoseValue.Should().Equal("The subject must be a single line.");
        Check(subject: new string('s', 201) + "{{number}}").Should().ContainKey("subject").WhoseValue.Should().Equal("The subject must be at most 200 characters.");
        Check(subject: new string('s', 190) + "{{number}}").Should().NotContainKey("subject");

        Check(html: " ").Should().ContainKey("html").WhoseValue.Should().Contain("Enter the HTML.");
        Check(html: GoodHtml + new string('x', 100_000)).Should().ContainKey("html").WhoseValue.Should().Equal("The HTML must be at most 100,000 characters.");
        Check(text: null).Should().ContainKey("text").WhoseValue.Should().Equal("Enter the plain text.");
        Check(text: "{{number}} {{link}}" + new string('x', 20_000)).Should().ContainKey("text").WhoseValue.Should().Equal("The plain text must be at most 20,000 characters.");
    }

    [Fact]
    public void Only_declared_and_automatic_placeholders_may_be_used()
    {
        Check(subject: "{{nope}} {{number}}").Should().ContainKey("subject").WhoseValue.Should().ContainSingle().Which.Should().Contain("{{nope}}");
        Check(html: GoodHtml + "{{nope}}").Should().ContainKey("html").WhoseValue.Should().ContainSingle().Which.Should().Contain("{{nope}}");
        Check(text: "{{number}} {{link}} {{nope}}").Should().ContainKey("text");
        Check(subject: "{{productName}} {{recipientName}}", text: "{{productName}} {{number}} {{link}}").Should().BeEmpty();
    }

    [Fact]
    public void Every_declared_placeholder_must_still_appear_in_the_html_or_the_text()
    {
        Check(html: "<p>{{number}}</p>", text: "{{number}}").Should().ContainKey("html").WhoseValue.Should().Equal("The template must still use {{link}}.");
        Check(html: "<p>{{number}}</p>", text: "{{number}} {{link}}").Should().BeEmpty("the plain text still has the link");
        Check(html: "<p>{{link}}</p>", text: "plain").Should().ContainKey("html").WhoseValue.Should().Equal("The template must still use {{number}}.");
        Check(html: "<p>none</p>", text: "none").Should().ContainKey("html").WhoseValue.Should().Equal("The template must still use {{number}}.", "The template must still use {{link}}.");
    }

    [Theory]
    [InlineData("<script>alert(1)</script>", "<script>")]
    [InlineData("<iframe src=\"https://x.test\"></iframe>", "<iframe>")]
    [InlineData("<object data=\"x\"></object>", "<object>")]
    [InlineData("<embed src=\"x\">", "<embed>")]
    [InlineData("<form action=\"https://x.test\"></form>", "<form>")]
    [InlineData("<input type=\"text\">", "<input>")]
    [InlineData("<button>Go</button>", "<button>")]
    [InlineData("<base href=\"https://x.test/\">", "<base>")]
    [InlineData("<meta http-equiv=\"refresh\" content=\"0;url=https://x.test\">", "<meta http-equiv>")]
    [InlineData("<p onclick=\"x()\">a</p>", "on* attributes")]
    [InlineData("<img src=\"https://x.test/a.png\" onerror=\"x()\">", "on* attributes")]
    [InlineData("<a href=\"javascript:alert(1)\">a</a>", "javascript: URLs")]
    [InlineData("<a href=\" JaVa\tScRiPt:alert(1)\">a</a>", "javascript: URLs")]
    [InlineData("<a href=\"vbscript:x\">a</a>", "vbscript: URLs")]
    [InlineData("<a href=\"data:text/html;base64,AAAA\">a</a>", "data: URLs")]
    [InlineData("<img src=\"data:text/html;base64,AAAA\">", "data: URLs")]
    [InlineData("<img src=\"data:application/x;base64,AAAA\">", "data: URLs")]
    public void Each_blocked_item_is_reported_and_rejected(string fragment, string item)
    {
        Dictionary<string, string[]> errors = Check(html: GoodHtml + fragment);

        errors.Should().ContainKey("html").WhoseValue.Should().Equal($"This HTML contains content that is not allowed: {item}.");
    }

    [Fact]
    public void Several_blocked_items_are_listed_once_each()
    {
        Dictionary<string, string[]> errors = Check(html: GoodHtml + "<script></script><script></script><p onclick=\"a\" onmouseover=\"b\"></p>");

        errors["html"].Should().Equal("This HTML contains content that is not allowed: <script>, on* attributes.");
    }

    [Theory]
    [InlineData("<img src=\"data:image/png;base64,iVBORw0KGgo=\" alt=\"logo\">")]
    [InlineData("<img src=\"https://x.test/logo.png\" width=\"10\" style=\"border:0\">")]
    [InlineData("<meta charset=\"utf-8\">")]
    [InlineData("<a href=\"mailto:help@example.test\">Help</a>")]
    [InlineData("<table style=\"width:100%\"><tr><td>x</td></tr></table>")]
    [InlineData("<p data-online=\"1\" title=\"onclick\">text about script and onclick=</p>")]
    public void Ordinary_email_markup_is_allowed(string fragment) => Check(html: GoodHtml + fragment).Should().BeEmpty();

    [Fact]
    public void The_placeholder_in_a_link_is_not_mistaken_for_a_blocked_url() =>
        Check(html: "<a href=\"{{link}}\">{{number}}</a>").Should().BeEmpty();

    [Fact]
    public void The_templates_write_permission_is_declared_dangerous_and_the_routes_are_mapped()
    {
        Microsoft.AspNetCore.Builder.WebApplicationBuilder builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Admin"] = "Host=unused;Database=unused" });
        builder.Services.AddAtyaAdmin(admin => admin.AddModule<EmailModule>());
        using Microsoft.AspNetCore.Builder.WebApplication app = builder.Build();
        app.MapAtyaAdmin();

        app.Services.GetRequiredService<IAdminManifest>().Permissions.Should()
            .Contain(p => p.Name == "email.templates.write" && p.DisplayName == "Edit email templates" && p.IsDangerous);
        var endpoints = new Microsoft.AspNetCore.Routing.CompositeEndpointDataSource(((Microsoft.AspNetCore.Routing.IEndpointRouteBuilder)app).DataSources);
        string[] routes = endpoints.Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.Contains("/email/templates", StringComparison.Ordinal))
            .Select(e => $"{e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IHttpMethodMetadata>()!.HttpMethods.Single()} {e.RoutePattern.RawText}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        routes.Should().Equal(
            "GET /api/admin/email/templates",
            "GET /api/admin/email/templates/preview/{previewId}",
            "GET /api/admin/email/templates/{key}",
            "GET /api/admin/email/templates/{key}/versions",
            "GET /api/admin/email/templates/{key}/versions/{version:int}",
            "POST /api/admin/email/templates/{key}/preview",
            "POST /api/admin/email/templates/{key}/reset",
            "POST /api/admin/email/templates/{key}/test",
            "PUT /api/admin/email/templates/{key}");
    }
}

/// <summary>The template editor API against PostgreSQL and (for delivery) Mailpit; skipped without Docker.</summary>
[Collection(PostgresGroup.Name)]
public sealed class EmailTemplateEditorTests(PostgresFixture postgres, MailpitFixture mailpit) : IClassFixture<MailpitFixture>
{
    private const string AdminEmailAddress = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string Key = "test.values";
    private const string Marker = "MARKER-HTML-7731";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static readonly EmailTemplateDefinition ExtraTemplate = new(
        Key,
        "Values",
        "Your code {{code}}",
        "<p>Hello {{recipientName}}</p><p><a href=\"{{link}}\">Open</a></p><p>{{code}}</p>",
        "Hello {{recipientName}}\nOpen: {{link}}\nCode: {{code}}\n",
        ["link", "code"]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path) => new("/api/admin/email/templates" + path, UriKind.Relative);

    private static string Unique() => $"{Guid.NewGuid():N}@example.test";

    private static string Html(string extra = "") => $"<p>{Marker} {{{{recipientName}}}}</p><p><a href=\"{{{{link}}}}\">Open</a> {{{{code}}}}</p>{extra}";

    private static object Body(string subject = "Custom {{code}}", string? html = null, string text = "Open {{link}} code {{code}}", int version = 0) =>
        new { subject, html = html ?? Html(), text, version };

    [Fact]
    public async Task Startup_creates_the_two_override_tables_and_their_index()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        factory.CreateClient().Dispose();

        List<string> tables = await QueryStringsAsync(connectionString, "SELECT table_name FROM information_schema.tables WHERE table_schema = 'email' ORDER BY table_name");
        List<string> overrides = await QueryStringsAsync(connectionString, "SELECT column_name || ':' || data_type FROM information_schema.columns WHERE table_schema = 'email' AND table_name = 'template_overrides' ORDER BY ordinal_position");
        List<string> versions = await QueryStringsAsync(connectionString, "SELECT column_name || ':' || data_type FROM information_schema.columns WHERE table_schema = 'email' AND table_name = 'template_versions' ORDER BY ordinal_position");
        List<string> indexes = await QueryStringsAsync(connectionString, "SELECT indexname FROM pg_indexes WHERE schemaname = 'email' AND tablename = 'template_versions' AND indexname NOT LIKE 'PK_%'");

        tables.Should().BeEquivalentTo("__ef_migrations_history", "deliveries", "template_overrides", "template_previews", "template_versions");
        overrides.Should().Equal("key:text", "subject:text", "html:text", "text:text", "version:integer", "updated_at:timestamp with time zone", "updated_by_id:uuid", "updated_by_email:text");
        versions.Should().Equal(
            "id:bigint", "key:text", "version:integer", "subject:text", "html:text", "text:text", "action:text", "changed_at:timestamp with time zone", "changed_by_id:uuid", "changed_by_email:text");
        indexes.Should().Equal("ix_template_versions_key");
    }

    [Fact]
    public async Task Save_history_conflict_and_reset_work_on_a_template_with_a_dotted_key()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);

        EmailTemplateDetail start = (await admin.GetFromJsonAsync<EmailTemplateDetail>(Url("/" + Key), Ct))!;
        start.Key.Should().Be(Key);
        start.ModuleId.Should().Be("test");
        start.Placeholders.Should().Equal("link", "code");
        start.AutomaticPlaceholders.Should().Equal("productName", "recipientName");
        start.IsCustomized.Should().BeFalse();
        start.Version.Should().Be(0);
        start.UpdatedAt.Should().BeNull();
        start.UpdatedBy.Should().BeNull();
        start.Current.Should().Be(start.Default);
        start.Default.Subject.Should().Be("Your code {{code}}");

        HttpResponseMessage first = await admin.PutAsJsonAsync(Url("/" + Key), Body(), Ct);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        EmailTemplateDetail saved = (await first.Content.ReadFromJsonAsync<EmailTemplateDetail>(Ct))!;
        saved.IsCustomized.Should().BeTrue();
        saved.Version.Should().Be(1);
        saved.UpdatedBy.Should().Be(AdminEmailAddress);
        saved.UpdatedAt.Should().NotBeNull();
        saved.Current.Subject.Should().Be("Custom {{code}}");
        saved.Current.Html.Should().Contain(Marker);
        saved.Default.Should().Be(start.Default);

        HttpResponseMessage stale = await admin.PutAsJsonAsync(Url("/" + Key), Body(subject: "Other {{code}}"), Ct);
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Problem(stale)).GetProperty("detail").GetString().Should().Be("Someone else changed this template. Reload and try again.");

        EmailTemplateDetail second = (await (await admin.PutAsJsonAsync(Url("/" + Key), Body(subject: "Second {{code}}", version: 1), Ct)).Content.ReadFromJsonAsync<EmailTemplateDetail>(Ct))!;
        second.Version.Should().Be(2);
        EmailTemplateDetail same = (await (await admin.PutAsJsonAsync(Url("/" + Key), Body(subject: "Second {{code}}", version: 2), Ct)).Content.ReadFromJsonAsync<EmailTemplateDetail>(Ct))!;
        same.Version.Should().Be(2, "saving the same content creates no version");

        EmailTemplateListItem listed = (await admin.GetFromJsonAsync<EmailTemplateListItem[]>(new Uri("/api/admin/email/templates", UriKind.Relative), Ct))!.Single(t => t.Key == Key);
        (listed.IsCustomized, listed.Version, listed.Subject, listed.UpdatedBy).Should().Be((true, 2, "Second {{code}}", AdminEmailAddress));
        (await admin.GetFromJsonAsync<EmailTemplateListItem[]>(new Uri("/api/admin/email/templates", UriKind.Relative), Ct))!.Single(t => t.Key == "email.test").IsCustomized.Should().BeFalse();

        AdminPagedResult<TemplateVersionItem> history = (await admin.GetFromJsonAsync<AdminPagedResult<TemplateVersionItem>>(Url($"/{Key}/versions"), Ct))!;
        history.Items.Select(i => (i.Version, i.Action, i.Subject, i.ChangedBy)).Should().Equal((2, "update", "Second {{code}}", AdminEmailAddress), (1, "update", "Custom {{code}}", AdminEmailAddress));
        (history.PageNumber, history.PageSize, history.TotalCount, history.TotalPages).Should().Be((1, 50, 2, 1));
        (await admin.GetFromJsonAsync<AdminPagedResult<TemplateVersionItem>>(Url($"/{Key}/versions?page=2&pageSize=1"), Ct))!.Items.Should().ContainSingle().Which.Version.Should().Be(1);
        TemplateVersionDetail v1 = (await admin.GetFromJsonAsync<TemplateVersionDetail>(Url($"/{Key}/versions/1"), Ct))!;
        (v1.Subject, v1.Action).Should().Be(("Custom {{code}}", "update"));
        v1.Html.Should().Contain(Marker);

        (await admin.PostAsJsonAsync(Url($"/{Key}/reset"), new { version = 1 }, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        HttpResponseMessage reset = await admin.PostAsJsonAsync(Url($"/{Key}/reset"), new { version = 2 }, Ct);
        reset.StatusCode.Should().Be(HttpStatusCode.OK);
        EmailTemplateDetail back = (await reset.Content.ReadFromJsonAsync<EmailTemplateDetail>(Ct))!;
        (back.IsCustomized, back.Version).Should().Be((false, 0));
        back.Current.Should().Be(back.Default);

        AdminPagedResult<TemplateVersionItem> afterReset = (await admin.GetFromJsonAsync<AdminPagedResult<TemplateVersionItem>>(Url($"/{Key}/versions"), Ct))!;
        afterReset.Items.Select(i => (i.Version, i.Action)).Should().Equal((2, "reset"), (2, "update"), (1, "update"));
        (await admin.GetFromJsonAsync<TemplateVersionDetail>(Url($"/{Key}/versions/2"), Ct))!.Action.Should().Be("update", "the version number points at the saved content");

        EmailTemplateDetail again = (await (await admin.PutAsJsonAsync(Url("/" + Key), Body(subject: "Again {{code}}"), Ct)).Content.ReadFromJsonAsync<EmailTemplateDetail>(Ct))!;
        again.Version.Should().Be(3, "version numbers keep counting after a reset");
        (await admin.PostAsJsonAsync(Url($"/{Key}/reset"), new { version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Unknown_keys_and_versions_are_404()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        const string ghost = "ghost.template";

        (await admin.GetAsync(Url("/" + ghost), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PutAsJsonAsync(Url("/" + ghost), Body(), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync(Url($"/{ghost}/reset"), new { version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync(Url($"/{ghost}/preview"), new { subject = "s", html = "h", text = "t" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync(Url($"/{ghost}/test"), new { to = Unique(), subject = "s", html = "h", text = "t" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(Url($"/{ghost}/versions"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(Url($"/{Key}/versions/9"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(Url("/preview/0123456789abcdef0123456789abcdef"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(Url($"/{Key}/versions?pageSize=201"), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Invalid_drafts_are_refused_with_field_errors_and_nothing_is_saved()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);

        async Task<Dictionary<string, string[]>> Errors(object body)
        {
            HttpResponseMessage response = await admin.PutAsJsonAsync(Url("/" + Key), body, Ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            return (await Problem(response)).GetProperty("errors").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
        }

        (await Errors(Body(subject: "")))["subject"].Should().Equal("Enter a subject.");
        (await Errors(Body(subject: "two\nlines {{code}}")))["subject"].Should().Equal("The subject must be a single line.");
        (await Errors(Body(subject: new string('s', 201))))["subject"].Should().Equal("The subject must be at most 200 characters.");
        (await Errors(Body(text: "")))["text"].Should().Equal("Enter the plain text.");
        (await Errors(Body(text: "{{link}} {{code}} {{unknown}}")))["text"].Single().Should().Contain("{{unknown}}");
        (await Errors(Body(html: "<p>{{recipientName}}</p>", text: "nothing")))["html"].Should().Equal("The template must still use {{link}}.", "The template must still use {{code}}.");
        (await Errors(Body(html: Html("<script>x()</script>"))))["html"].Should().Equal("This HTML contains content that is not allowed: <script>.");
        (await Errors(Body(html: Html("<a href=\"javascript:x()\" onclick=\"y()\">z</a>"))))["html"].Should().Equal("This HTML contains content that is not allowed: javascript: URLs, on* attributes.");

        (await admin.GetFromJsonAsync<EmailTemplateDetail>(Url("/" + Key), Ct))!.IsCustomized.Should().BeFalse();
        (await admin.GetFromJsonAsync<AdminPagedResult<TemplateVersionItem>>(Url($"/{Key}/versions"), Ct))!.TotalCount.Should().Be(0);

        // The same checks guard preview and test send.
        HttpResponseMessage preview = await admin.PostAsJsonAsync(Url($"/{Key}/preview"), new { subject = "x", html = Html("<iframe></iframe>"), text = "{{link}} {{code}}" }, Ct);
        preview.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        HttpResponseMessage test = await admin.PostAsJsonAsync(Url($"/{Key}/test"), new { to = "not-an-address", subject = "x", html = Html(), text = "{{link}} {{code}}" }, Ct);
        test.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Problem(test)).GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().Equal("to");
    }

    [Fact]
    public async Task Mail_uses_the_customised_template_and_falls_back_after_a_reset()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        IAdminEmailSender sender = factory.Services.GetRequiredService<IAdminEmailSender>();
        string before = Unique();
        string during = Unique();
        string after = Unique();
        AdminEmail Mail(string to) => new(Key, to, "Sam", new Dictionary<string, string> { ["link"] = "https://x.test/l?a=1&b=2", ["code"] = "K-42" });

        await sender.SendAsync(Mail(before), Ct);
        MailpitMessage original = (await mailpit.WaitForMessagesAsync(before, 1, Ct)).Should().ContainSingle().Which;
        original.Subject.Should().Be("Your code K-42");
        original.Html.Should().NotContain(Marker);

        (await admin.PutAsJsonAsync(Url("/" + Key), Body(subject: "Custom for {{productName}}: {{code}}"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        await sender.SendAsync(Mail(during), Ct);
        MailpitMessage custom = (await mailpit.WaitForMessagesAsync(during, 1, Ct)).Should().ContainSingle().Which;
        custom.Subject.Should().Be("Custom for Atya Admin: K-42");
        custom.Html.Should().Contain(Marker).And.Contain("href=\"https://x.test/l?a=1&amp;b=2\"");
        custom.Text.Should().Contain("Open https://x.test/l?a=1&b=2 code K-42");

        (await admin.PostAsJsonAsync(Url($"/{Key}/reset"), new { version = 1 }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        await sender.SendAsync(Mail(after), Ct);
        MailpitMessage restored = (await mailpit.WaitForMessagesAsync(after, 1, Ct)).Should().ContainSingle().Which;
        restored.Subject.Should().Be("Your code K-42");
        restored.Html.Should().NotContain(Marker);
    }

    [Fact]
    public async Task Previews_expire_after_five_minutes_and_belong_to_one_user()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        factory.CreateClient().Dispose();
        var clock = new MovableClock();
        var store = new PreviewStore(factory.Services.GetRequiredService<IServiceScopeFactory>(), clock);
        var user = Guid.NewGuid();

        string id = await store.AddAsync(user, "<p>hello</p>", Ct);

        id.Should().MatchRegex("^[0-9a-f]{32}$");
        (await store.GetAsync(id, user, Ct)).Should().Be("<p>hello</p>");
        (await store.GetAsync(id, Guid.NewGuid(), Ct)).Should().BeNull("another user cannot read it");
        (await store.GetAsync("unknown", user, Ct)).Should().BeNull();
        clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        (await store.GetAsync(id, user, Ct)).Should().NotBeNull();
        clock.Advance(TimeSpan.FromSeconds(2));
        (await store.GetAsync(id, user, Ct)).Should().BeNull("five minutes passed");
    }

    [Fact]
    public async Task A_user_keeps_only_the_newest_previews()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        factory.CreateClient().Dispose();
        var clock = new MovableClock();
        var store = new PreviewStore(factory.Services.GetRequiredService<IServiceScopeFactory>(), clock);
        var user = Guid.NewGuid();
        var someoneElse = Guid.NewGuid();
        string theirs = await store.AddAsync(someoneElse, "theirs", Ct);

        var ids = new List<string>();
        for (int i = 0; i < PreviewStore.MaxPerUser + 5; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            ids.Add(await store.AddAsync(user, "doc" + i, Ct));
        }

        foreach (string id in ids.Take(5))
        {
            (await store.GetAsync(id, user, Ct)).Should().BeNull();
        }

        foreach (string id in ids.Skip(5))
        {
            (await store.GetAsync(id, user, Ct)).Should().NotBeNull();
        }

        (await store.GetAsync(theirs, someoneElse, Ct)).Should().Be("theirs", "the limit is per user");
    }

    [Fact]
    public async Task Expired_previews_are_deleted_when_a_preview_is_created_and_by_retention()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        factory.CreateClient().Dispose();
        var clock = new MovableClock();
        IServiceScopeFactory scopes = factory.Services.GetRequiredService<IServiceScopeFactory>();
        var store = new PreviewStore(scopes, clock);
        var retention = new EmailRetentionService(scopes, factory.Services.GetRequiredService<IAdminSettings>(), clock, NullLogger<EmailRetentionService>.Instance);
        await store.AddAsync(Guid.NewGuid(), "first", Ct);

        clock.Advance(PreviewStore.Lifetime);
        await store.AddAsync(Guid.NewGuid(), "second", Ct);
        (await QueryStringsAsync(connectionString, "SELECT html FROM email.template_previews")).Should().Equal("second");

        clock.Advance(PreviewStore.Lifetime);
        await retention.PurgeAsync(Ct);
        (await QueryStringsAsync(connectionString, "SELECT html FROM email.template_previews")).Should().BeEmpty();
    }

    [Fact]
    public async Task The_preview_document_has_its_own_headers_and_every_other_route_keeps_the_strict_ones()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        await CreateUserAsync(factory, "other@example.test", AdminPermissions.AdminAccess, EmailModule.ReadPermission);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        using HttpClient other = await SignInAsync(factory, "other@example.test");

        HttpResponseMessage preview = await admin.PostAsJsonAsync(Url($"/{Key}/preview"), new { subject = "Code {{code}} for {{productName}}", html = Html(), text = "Open {{link}} code {{code}}" }, Ct);
        preview.StatusCode.Should().Be(HttpStatusCode.OK);
        TemplatePreviewResponse result = (await preview.Content.ReadFromJsonAsync<TemplatePreviewResponse>(Ct))!;
        result.Subject.Should().Be("Code [code] for Atya Admin");
        result.Text.Should().Be("Open http://localhost/admin/preview-link code [code]");
        result.PreviewId.Should().MatchRegex("^[0-9a-f]{32}$");

        HttpResponseMessage document = await admin.GetAsync(Url("/preview/" + result.PreviewId), Ct);
        document.StatusCode.Should().Be(HttpStatusCode.OK);
        document.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
        Header(document, "Content-Security-Policy").Should().Be("default-src 'none'; style-src 'unsafe-inline'; img-src https: data:; font-src https: data:; frame-ancestors 'self'; sandbox");
        Header(document, "X-Frame-Options").Should().Be("SAMEORIGIN");
        Header(document, "Cache-Control").Should().Be("no-store");
        string body = await document.Content.ReadAsStringAsync(Ct);
        body.Should().Contain(Marker).And.Contain("Alex Example").And.Contain("href=\"http://localhost/admin/preview-link\"").And.Contain("[code]");

        HttpResponseMessage api = await admin.GetAsync(new Uri("/api/admin/email/templates", UriKind.Relative), Ct);
        Header(api, "Content-Security-Policy").Should().StartWith("default-src 'self'; script-src 'self'").And.Contain("frame-ancestors 'none'");
        Header(api, "X-Frame-Options").Should().Be("DENY");
        Header(api, "Cache-Control").Should().Be("no-store");

        HttpResponseMessage detail = await admin.GetAsync(Url("/" + Key), Ct);
        Header(detail, "Content-Security-Policy").Should().Contain("default-src 'self'");
        Header(detail, "X-Frame-Options").Should().Be("DENY");

        (await other.GetAsync(Url("/preview/" + result.PreviewId), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, "a preview is for the caller only");
        (await admin.GetAsync(Url("/preview/" + result.PreviewId), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.CreateClient().GetAsync(Url("/preview/" + result.PreviewId), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // A draft with an active element is refused, so no document with it is ever served.
        HttpResponseMessage bad = await admin.PostAsJsonAsync(Url($"/{Key}/preview"), new { subject = "x", html = Html("<script>x()</script>"), text = "{{link}} {{code}}" }, Ct);
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.GetFromJsonAsync<EmailTemplateDetail>(Url("/" + Key), Ct))!.IsCustomized.Should().BeFalse("a preview saves nothing");
    }

    [Fact]
    public async Task A_draft_can_be_sent_as_a_test_and_changes_nothing_saved()
    {
        RequireMailpit();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);
        string address = Unique();

        HttpResponseMessage response = await admin.PostAsJsonAsync(
            Url($"/{Key}/test"),
            new { to = address, subject = "Draft {{code}} / {{recipientName}}", html = Html(), text = "Open {{link}} code {{code}} {{productName}}" },
            Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        long id = (await response.Content.ReadFromJsonAsync<TestEmailResponse>(Ct))!.DeliveryId;
        id.Should().BeGreaterThan(0);
        MailpitMessage mail = (await mailpit.WaitForMessagesAsync(address, 1, Ct)).Should().ContainSingle().Which;
        mail.Subject.Should().Be("Draft [code] / Alex Example");
        mail.Html.Should().Contain(Marker).And.Contain("href=\"http://localhost/admin/preview-link\"");
        mail.Text.Should().Contain("Open http://localhost/admin/preview-link code [code] Atya Admin");

        (await admin.GetFromJsonAsync<EmailTemplateDetail>(Url("/" + Key), Ct))!.IsCustomized.Should().BeFalse();
        AuditEntryResponse entry = (await admin.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(new Uri("/api/admin/audit?action=email.templates.test", UriKind.Relative), Ct))!.Items.Should().ContainSingle().Which;
        (entry.Outcome, entry.StatusCode, entry.TargetType, entry.TargetId).Should().Be(("succeeded", 202, "email-template", Key));
        (await CountMatchingAsync(connectionString, "audit.audit_entries", Marker)).Should().Be(0);
    }

    [Fact]
    public async Task Audit_entries_record_the_changed_parts_and_the_version_but_never_the_html()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmailAddress);

        (await admin.PutAsJsonAsync(Url("/" + Key), Body(), Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync(Url("/" + Key), Body(subject: "Only the subject {{code}}", version: 1), Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync(Url("/" + Key), Body(subject: "Stale {{code}}"), Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PostAsJsonAsync(Url($"/{Key}/reset"), new { version = 2 }, Ct)).EnsureSuccessStatusCode();

        AuditEntryResponse[] updates = (await admin.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(new Uri("/api/admin/audit?action=email.templates.update", UriKind.Relative), Ct))!.Items.ToArray();
        updates.Select(e => (e.Outcome, e.StatusCode)).Should().Equal(("failed", 409), ("succeeded", 200), ("succeeded", 200));
        (string[] parts, int from, int to) = ChangeOf(updates[1]);
        parts.Should().Equal("subject");
        (from, to).Should().Be((1, 2));
        (string[] firstParts, int firstFrom, int firstTo) = ChangeOf(updates[2]);
        firstParts.Should().Equal("subject", "html", "text");
        (firstFrom, firstTo).Should().Be((0, 1));
        updates[1].TargetType.Should().Be("email-template");
        updates[1].TargetId.Should().Be(Key);

        AuditEntryResponse reset = (await admin.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(new Uri("/api/admin/audit?action=email.templates.reset", UriKind.Relative), Ct))!.Items.Should().ContainSingle().Which;
        reset.Outcome.Should().Be("succeeded");
        reset.Changes!.Value.EnumerateArray().Single().GetProperty("field").GetString().Should().Be("version");

        foreach (string secret in new[] { Marker, "Open {{link}}", "<p>" })
        {
            (await CountMatchingAsync(connectionString, "audit.audit_entries", secret)).Should().Be(0, $"the audit log must never hold '{secret}'");
        }
    }

    [Fact]
    public async Task Reading_needs_email_read_and_editing_needs_templates_write()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, smtp: false);
        await CreateUserAsync(factory, "nobody@example.test", AdminPermissions.AdminAccess);
        await CreateUserAsync(factory, "reader@example.test", AdminPermissions.AdminAccess, EmailModule.ReadPermission);
        await CreateUserAsync(factory, "sender@example.test", AdminPermissions.AdminAccess, EmailModule.ReadPermission, EmailModule.WritePermission);
        await CreateUserAsync(factory, "editor@example.test", AdminPermissions.AdminAccess, EmailModule.TemplatesWritePermission);
        using HttpClient anonymous = factory.CreateClient();
        using HttpClient nobody = await SignInAsync(factory, "nobody@example.test");
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        using HttpClient sender = await SignInAsync(factory, "sender@example.test");
        using HttpClient editor = await SignInAsync(factory, "editor@example.test");
        object draft = new { subject = "x {{code}}", html = Html(), text = "{{link}} {{code}}" };
        object testDraft = new { to = Unique(), subject = "x {{code}}", html = Html(), text = "{{link}} {{code}}" };

        (await anonymous.GetAsync(Url("/" + Key), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        foreach (string path in new[] { "", "/" + Key, $"/{Key}/versions", $"/{Key}/versions/1" })
        {
            (await nobody.GetAsync(Url(path), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            (await editor.GetAsync(Url(path), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }

        foreach (HttpClient client in new[] { nobody, editor })
        {
            (await client.PostAsJsonAsync(Url($"/{Key}/preview"), draft, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await reader.GetAsync(Url("/" + Key), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetAsync(Url($"/{Key}/versions"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.PostAsJsonAsync(Url($"/{Key}/preview"), draft, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        foreach (HttpClient client in new[] { nobody, reader, sender })
        {
            (await client.PutAsJsonAsync(Url("/" + Key), Body(), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "email.write (test emails) is not email.templates.write");
            (await client.PostAsJsonAsync(Url($"/{Key}/reset"), new { version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await client.PostAsJsonAsync(Url($"/{Key}/test"), testDraft, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await editor.PutAsJsonAsync(Url("/" + Key), Body(), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetFromJsonAsync<EmailTemplateDetail>(Url("/" + Key), Ct))!.Version.Should().Be(1);
        (await editor.PostAsJsonAsync(Url($"/{Key}/reset"), new { version = 1 }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static string Header(HttpResponseMessage response, string name) => string.Join(", ", response.Headers.GetValues(name));

    private static async Task<JsonElement> Problem(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.Clone();

    private static (string[] Parts, int From, int To) ChangeOf(AuditEntryResponse entry)
    {
        JsonElement[] changes = entry.Changes!.Value.EnumerateArray().ToArray();
        changes.Select(c => c.GetProperty("field").GetString()).Should().Equal("parts", "version");
        string[] parts = changes[0].GetProperty("new").EnumerateArray().Select(p => p.GetString()!).ToArray();
        return (parts, changes[1].GetProperty("old").GetInt32(), changes[1].GetProperty("new").GetInt32());
    }

    private void RequireMailpit() => Assert.SkipUnless(mailpit.IsAvailable, "Docker is not available; Mailpit integration test skipped.");

    private DemoHostFactory CreateHost(string connectionString, bool smtp = true)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmailAddress,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Email:Smtp:Host"] = null,
        };

        if (smtp)
        {
            settings["Admin:Email:Smtp:Host"] = mailpit.SmtpHost;
            settings["Admin:Email:Smtp:Port"] = mailpit.SmtpPort.ToString(CultureInfo.InvariantCulture);
            settings["Admin:Email:Smtp:Security"] = "None";
        }

        return new DemoHostFactory(connectionString, settings, configureServices: services =>
        {
            services.RemoveAll<EmailRetryPolicy>();
            services.AddSingleton(new EmailRetryPolicy(3, [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)]));

            // A template with placeholders, declared next to the module's own.
            ServiceDescriptor descriptor = services.Single(s => s.ServiceType == typeof(IAdminManifest));
            var inner = (IAdminManifest)descriptor.ImplementationInstance!;
            services.Replace(ServiceDescriptor.Singleton<IAdminManifest>(new ManifestWithTemplate(inner, ExtraTemplate)));
        });
    }

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory, string email)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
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

    private static async Task<long> CountMatchingAsync(string connectionString, string table, string text)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table} t WHERE strpos(t::text, @p) > 0", connection);
        command.Parameters.AddWithValue("p", text);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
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
}
