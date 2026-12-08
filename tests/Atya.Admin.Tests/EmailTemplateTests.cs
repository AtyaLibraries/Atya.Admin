using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

/// <summary>Unit tests that need no database: ADM0015, placeholders, rendering and what the Email module declares.</summary>
public sealed class EmailTemplateTests
{
    private static EmailTemplateDefinition Template(
        string key = "orders.shipped",
        string subject = "Order {{number}} shipped",
        string html = "<p>Hi {{recipientName}}, order {{number}} is on its way: {{link}}</p>",
        string text = "Hi {{recipientName}}, order {{number}} is on its way: {{link}}",
        params string[] placeholders) =>
        new(key, "Order shipped", subject, html, text, placeholders.Length == 0 ? ["number", "link"] : placeholders);

    private static Action BuildWith(params EmailTemplateDefinition[] templates) =>
        () => new AdminBuilder(new ServiceCollection())
            .AddModule(new TemplateModule("orders", templates))
            .Build();

    [Fact]
    public void A_valid_template_passes_and_reaches_the_manifest()
    {
        AdminManifest manifest = new AdminBuilder(new ServiceCollection())
            .AddModule(new TemplateModule("orders", [Template()]))
            .Build();

        AdminEmailTemplateInfo info = manifest.EmailTemplates.Where(t => t.ModuleId is not null).Should().ContainSingle().Which; // the platform's own admin.* templates are there too
        info.ModuleId.Should().Be("orders");
        info.Definition.Key.Should().Be("orders.shipped");
    }

    [Fact]
    public void A_template_may_use_the_automatic_placeholders_without_declaring_them()
    {
        EmailTemplateDefinition template = Template(
            subject: "{{productName}}",
            html: "<p>{{recipientName}}</p>",
            text: "{{recipientName}} {{productName}}",
            placeholders: ["x"]);
        EmailTemplateDefinition plain = template with { Html = "<p>{{recipientName}} {{x}}</p>" };

        BuildWith(plain).Should().NotThrow();
    }

    [Theory]
    [InlineData("shipped")]
    [InlineData("Orders.Shipped")]
    [InlineData("orders.")]
    [InlineData("orders.ship ped")]
    [InlineData("billing.invoice")]
    [InlineData("admin.invitation")]
    [InlineData("ordersx.shipped")]
    public void ADM0015_rejects_malformed_keys_and_keys_of_another_module(string key) =>
        BuildWith(Template(key)).Should().Throw<AdminConfigurationException>()
            .Which.ErrorId.Should().Be(AdminErrorIds.InvalidEmailTemplate).And.Be("ADM0015");

    [Fact]
    public void ADM0015_rejects_a_duplicate_key()
    {
        Action build = BuildWith(Template(), Template());

        build.Should().Throw<AdminConfigurationException>().Where(e => e.ErrorId == "ADM0015" && e.Message.Contains("twice", StringComparison.Ordinal));
    }

    [Fact]
    public void Different_modules_may_use_the_same_template_name()
    {
        Action build = () => new AdminBuilder(new ServiceCollection())
            .AddModule(new TemplateModule("orders", [Template("orders.shipped")]))
            .AddModule(new TemplateModule("orders2", [Template("orders2.shipped")]))
            .Build();

        build.Should().NotThrow("different modules have different prefixes");
    }

    [Theory]
    [InlineData("subject")]
    [InlineData("html")]
    [InlineData("text")]
    public void ADM0015_rejects_a_placeholder_that_is_used_but_not_declared(string where)
    {
        EmailTemplateDefinition template = where switch
        {
            "subject" => Template(subject: "Order {{number}} {{extra}}"),
            "html" => Template(html: "<p>{{number}} {{link}} {{extra}}</p>"),
            _ => Template(text: "{{number}} {{link}} {{extra}}"),
        };

        BuildWith(template).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == "ADM0015" && e.Message.Contains("{{extra}}", StringComparison.Ordinal) && e.Message.Contains("without declaring", StringComparison.Ordinal));
    }

    [Fact]
    public void ADM0015_rejects_a_placeholder_that_is_declared_but_never_used() =>
        BuildWith(Template(placeholders: ["number", "link", "ghost"])).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == "ADM0015" && e.Message.Contains("'ghost'", StringComparison.Ordinal));

    [Fact]
    public void A_placeholder_used_in_only_one_of_the_three_parts_counts_as_used()
    {
        EmailTemplateDefinition template = new("orders.shipped", "Shipped", "Shipped", "<p>Hello</p>", "Plain {{link}}", ["link"]);

        BuildWith(template).Should().NotThrow();
    }

    [Fact]
    public void ADM0015_rejects_declaring_an_automatic_placeholder() =>
        BuildWith(Template(placeholders: ["number", "link", "productName"])).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == "ADM0015" && e.Message.Contains("automatically", StringComparison.Ordinal));

    [Fact]
    public void Placeholders_with_spaces_or_symbols_are_plain_text_not_placeholders()
    {
        EmailPlaceholders.Find("{{ link }} {{a-b}} {single} {{1x}} {{link}}{{link}}").Should().Equal("link");
        EmailPlaceholders.Find(null).Should().BeEmpty();
    }

    [Fact]
    public void Platform_templates_are_checked_against_the_admin_prefix()
    {
        // The platform's own list is filled by the platform features; it must always pass.
        new AdminBuilder(new ServiceCollection()).Build().EmailTemplates.Should().OnlyContain(t => t.ModuleId == null && t.Definition.Key.StartsWith("admin.", StringComparison.Ordinal));
    }

    [Fact]
    public void Platform_template_rules_use_the_admin_prefix()
    {
        Action wrongPrefix = () => AdminModuleGraph.ValidateEmailTemplates([new AdminEmailTemplateInfo(null, Template("orders.shipped"))]);
        Action rightPrefix = () => AdminModuleGraph.ValidateEmailTemplates([new AdminEmailTemplateInfo(null, Template("admin.invitation"))]);

        wrongPrefix.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be("ADM0015");
        rightPrefix.Should().NotThrow();
    }

    [Fact]
    public void Values_are_html_encoded_in_the_html_body_and_plain_in_the_text_and_subject()
    {
        EmailTemplateDefinition template = Template();
        var values = new Dictionary<string, string> { ["number"] = "<b>7</b> & \"co\"", ["link"] = "https://x.test/a?b=1&c=2" };

        RenderedEmail mail = EmailRenderer.Render(template, values, "Acme <Admin>", "Sam & Co");

        mail.Html.Should().Be("<p>Hi Sam &amp; Co, order &lt;b&gt;7&lt;/b&gt; &amp; &quot;co&quot; is on its way: https://x.test/a?b=1&amp;c=2</p>");
        mail.Text.Should().Be("Hi Sam & Co, order <b>7</b> & \"co\" is on its way: https://x.test/a?b=1&c=2");
        mail.Subject.Should().Be("Order <b>7</b> & \"co\" shipped");
    }

    [Fact]
    public void The_automatic_placeholders_are_filled_and_the_subject_stays_on_one_line()
    {
        EmailTemplateDefinition template = new("orders.hello", "Hello", "Hi {{recipientName}} from {{productName}}", "<p>{{productName}}</p>", "{{productName}}", []);

        RenderedEmail mail = EmailRenderer.Render(template, new Dictionary<string, string>(), "Atya\r\nBcc: evil@example.test", "Sam\nLee");

        mail.Subject.Should().NotContain("\n").And.NotContain("\r");
        mail.Subject.Should().Be("Hi Sam Lee from Atya Bcc: evil@example.test");
    }

    [Fact]
    public void A_value_that_looks_like_a_placeholder_is_not_expanded_again()
    {
        EmailTemplateDefinition template = new("orders.x", "X", "S", "<p>{{a}}</p>", "{{a}} {{b}}", ["a", "b"]);
        var values = new Dictionary<string, string> { ["a"] = "{{b}}", ["b"] = "SECRET" };

        RenderedEmail mail = EmailRenderer.Render(template, values, "P", "R");

        mail.Text.Should().Be("{{b}} SECRET");
    }

    [Fact]
    public void Missing_values_are_reported_by_name()
    {
        EmailRenderer.Missing(Template(), new Dictionary<string, string> { ["number"] = "1" }).Should().Equal("link");
    }

    [Fact]
    public void The_Email_module_declares_its_permissions_settings_template_navigation_and_endpoints()
    {
        using WebApplication app = BuildApp();
        IAdminManifest manifest = app.Services.GetRequiredService<IAdminManifest>();

        manifest.Permissions.Should().Contain(p => p.Name == "email.read" && p.DisplayName == "View email delivery" && !p.IsDangerous);
        manifest.Permissions.Should().Contain(p => p.Name == "email.write" && p.DisplayName == "Send test emails" && p.IsDangerous);
        manifest.Navigation.Should().ContainSingle(n => n.Id == "email.deliveries")
            .Which.Should().Be(new NavigationItem("email.deliveries", "Email", "/email", "mail", "Platform", 55, "email.read"));

        SettingDefinition[] settings = manifest.Settings.Where(s => s.ModuleId == "email").Select(s => s.Definition).ToArray();
        settings.Select(s => s.Key).Should().Equal(
            "email.sender.address",
            "email.sender.name",
            "email.branding.product-name",
            "email.delivery.enabled",
            "email.log.retention-days",
            "email.alerts.new-sign-in",
            "email.alerts.passkeys");
        SettingDefinition Setting(string key) => settings.Single(s => s.Key == key);
        Setting("email.sender.address").Should().Match<SettingDefinition>(s => s.Type == SettingType.String && s.Required && (string)s.DefaultValue! == "no-reply@localhost");
        Setting("email.sender.name").DefaultValue.Should().Be("Atya Admin");
        Setting("email.branding.product-name").DefaultValue.Should().Be("Atya Admin");
        Setting("email.delivery.enabled").Should().Match<SettingDefinition>(s => s.Type == SettingType.Boolean && (bool)s.DefaultValue! == true);
        Setting("email.log.retention-days").Should().Match<SettingDefinition>(s => s.Type == SettingType.Integer && (long)s.DefaultValue! == 30L && s.Min == 1 && s.Max == 3650);
        Setting("email.alerts.new-sign-in").DefaultValue.Should().Be(true);
        Setting("email.alerts.passkeys").DefaultValue.Should().Be(true);

        EmailTemplateDefinition test = manifest.EmailTemplates.Single(t => t.ModuleId == "email").Definition;
        test.Key.Should().Be("email.test");
        test.DisplayName.Should().Be("Test email");
        test.Placeholders.Should().BeEmpty();

        var endpoints = new CompositeEndpointDataSource(((IEndpointRouteBuilder)app).DataSources);
        string[] emailRoutes = endpoints.Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/admin/email/", StringComparison.Ordinal))
            .Select(e => $"{e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IHttpMethodMetadata>()!.HttpMethods.Single()} {e.RoutePattern.RawText}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        emailRoutes.Should().Contain(["GET /api/admin/email/deliveries", "GET /api/admin/email/status", "GET /api/admin/email/templates", "POST /api/admin/email/test"]);
        endpoints.Endpoints.Select(e => e.Metadata.GetMetadata<AdminAuditAction>()?.Name).Should().Contain("email.test");
    }

    [Fact]
    public void The_Email_module_replaces_the_no_op_sender_and_is_enabled_only_with_a_host()
    {
        using WebApplication without = BuildApp();
        IAdminEmailSender sender = without.Services.GetRequiredService<IAdminEmailSender>();
        sender.Should().BeOfType<QueuedAdminEmailSender>();
        sender.IsEnabled.Should().BeFalse("no SMTP host is configured");

        using WebApplication with = BuildApp(new Dictionary<string, string?> { ["Admin:Email:Smtp:Host"] = "smtp.example.test" });
        with.Services.GetRequiredService<IAdminEmailSender>().IsEnabled.Should().BeTrue();
        with.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<EmailOptions>>().Value.Smtp.Port.Should().Be(587);
        with.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<EmailOptions>>().Value.Smtp.Security.Should().Be(EmailSecurity.StartTls);
    }

    [Fact]
    public async Task Sending_an_unknown_template_is_refused()
    {
        using WebApplication app = BuildApp();
        IAdminEmailSender sender = app.Services.GetRequiredService<IAdminEmailSender>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        Func<Task> unknown = async () => await sender.SendAsync(new AdminEmail("ghost.template", "a@example.test", null, new Dictionary<string, string>()), ct);
        await unknown.Should().ThrowAsync<ArgumentException>().WithMessage("*ghost.template*");
    }

    private static WebApplication BuildApp(IReadOnlyDictionary<string, string?>? configuration = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Admin"] = "Host=unused;Database=unused" });
        if (configuration is not null)
        {
            builder.Configuration.AddInMemoryCollection(configuration);
        }

        builder.Services.AddAtyaAdmin(admin => admin
            .AddModule<Atya.Admin.Settings.SettingsModule>()
            .AddModule<AuditModule>()
            .AddModule<EmailModule>());
        WebApplication app = builder.Build();
        app.MapAtyaAdmin();
        return app;
    }

    private sealed class TemplateModule(string id, IReadOnlyList<EmailTemplateDefinition> templates) : IAdminModule
    {
        public AdminModuleDescriptor Descriptor { get; } = new(id, id);

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void Contribute(IAdminContributions contributions)
        {
            foreach (EmailTemplateDefinition template in templates)
            {
                contributions.EmailTemplate(template);
            }
        }

        public void MapEndpoints(RouteGroupBuilder group)
        {
        }
    }
}
