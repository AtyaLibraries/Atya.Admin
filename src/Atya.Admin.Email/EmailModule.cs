using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atya.Admin.Email;

/// <summary>
/// The "Email" page and API: sends admin emails over SMTP (MailKit) from a background queue with retries, keeps a delivery log and sends test emails.
/// Owns the PostgreSQL schema <c>email</c>. Register with <c>admin.AddModule&lt;EmailModule&gt;()</c> (after <c>AuditModule</c> and <c>SettingsModule</c> so its settings are editable and its test email audited);
/// it replaces the platform's no-op <see cref="IAdminEmailSender"/>. SMTP configuration lives under <c>Admin:Email:Smtp</c> (<c>Host</c>, <c>Port</c>, <c>Security</c>, <c>UserName</c>, <c>Password</c>), never in settings.
/// </summary>
public sealed class EmailModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "email";

    /// <summary>View the delivery log, status and templates.</summary>
    public const string ReadPermission = "email.read";

    /// <summary>Send test emails.</summary>
    public const string WritePermission = "email.write";

    /// <summary>Customise email templates.</summary>
    public const string TemplatesWritePermission = "email.templates.write";

    /// <summary>Setting: the From address.</summary>
    public const string SenderAddressSetting = "email.sender.address";

    /// <summary>Setting: the From name.</summary>
    public const string SenderNameSetting = "email.sender.name";

    /// <summary>Setting: the product name every email shows (<c>{{productName}}</c>).</summary>
    public const string ProductNameSetting = "email.branding.product-name";

    /// <summary>Setting: whether emails are delivered (off: they are logged as <c>skipped</c>).</summary>
    public const string DeliveryEnabledSetting = "email.delivery.enabled";

    /// <summary>Setting: how many days delivery rows are kept.</summary>
    public const string RetentionDaysSetting = "email.log.retention-days";

    /// <summary>Setting: alert when a browser not seen before signs in.</summary>
    public const string NewSignInAlertSetting = "email.alerts.new-sign-in";

    /// <summary>Setting: alert when a passkey is added or removed.</summary>
    public const string PasskeyAlertSetting = "email.alerts.passkeys";

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "Email");

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<AdminOptions>()
            .Validate(admin => admin.CacheRefreshSeconds >= 0, "Admin:CacheRefreshSeconds must be 0 or more.");
        services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SectionName);
        // After migrating, fail the rows a stopped server left behind.
        services.AddAdminModuleDatabase<EmailDbContext>(
            EmailDbContext.Schema,
            afterMigrate: (provider, cancellationToken) => provider.GetRequiredService<EmailRecovery>().RecoverAsync(cancellationToken));
        services.AddSingleton<EmailInstance>();
        services.AddSingleton<EmailRecovery>();
        services.TryAddSingleton(EmailRetryPolicy.Default);
        services.TryAddSingleton<IEmailTransport, MailKitEmailTransport>();
        services.AddSingleton<EmailTemplateStore>();
        services.AddSingleton<PreviewStore>();
        services.AddSingleton<QueuedAdminEmailSender>();
        services.Replace(ServiceDescriptor.Singleton<IAdminEmailSender>(provider => provider.GetRequiredService<QueuedAdminEmailSender>()));
        services.AddHostedService<EmailDeliveryWorker>();
        services.AddHostedService<EmailRetentionService>();
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.Permission(new PermissionDefinition(ReadPermission, "View email delivery"));
        contributions.Permission(new PermissionDefinition(WritePermission, "Send test emails", IsDangerous: true));
        contributions.Permission(new PermissionDefinition(TemplatesWritePermission, "Edit email templates", IsDangerous: true));

        contributions.Setting(new SettingDefinition(
            SenderAddressSetting,
            "Sender address",
            SettingType.String,
            "no-reply@localhost",
            Description: "The From address of every email.",
            Group: "Sender"));
        contributions.Setting(new SettingDefinition(
            SenderNameSetting,
            "Sender name",
            SettingType.String,
            "Atya Admin",
            Description: "The From name of every email.",
            Group: "Sender",
            Required: false));
        contributions.Setting(new SettingDefinition(
            ProductNameSetting,
            "Product name",
            SettingType.String,
            "Atya Admin",
            Description: "Shown in emails as the name of the product.",
            Group: "Branding"));
        contributions.Setting(new SettingDefinition(
            DeliveryEnabledSetting,
            "Deliver emails",
            SettingType.Boolean,
            true,
            Description: "Turn off to log emails as skipped instead of sending them.",
            Group: "Delivery"));
        contributions.Setting(new SettingDefinition(
            RetentionDaysSetting,
            "Keep the delivery log for (days)",
            SettingType.Integer,
            30L,
            Description: "Delivery log rows older than this are deleted once a day.",
            Group: "Delivery log",
            Min: 1,
            Max: 3650));
        contributions.Setting(new SettingDefinition(
            NewSignInAlertSetting,
            "Email when a new browser signs in",
            SettingType.Boolean,
            true,
            Description: "Alerts a user when their account is used from a browser not seen before.",
            Group: "Security alerts"));
        contributions.Setting(new SettingDefinition(
            PasskeyAlertSetting,
            "Email when a passkey changes",
            SettingType.Boolean,
            true,
            Description: "Alerts a user when a passkey is added to or removed from their account.",
            Group: "Security alerts"));

        contributions.EmailTemplate(new EmailTemplateDefinition(
            EmailEndpoints.TestTemplate,
            "Test email",
            "Test email from {{productName}}",
            "<p>Hello {{recipientName}},</p><p>This is a test email from {{productName}}. If you can read it, sending email works.</p>",
            "Hello {{recipientName}},\n\nThis is a test email from {{productName}}. If you can read it, sending email works.\n",
            []));

        contributions.Navigation(new NavigationItem("email.deliveries", "Email", "/email", Icon: "mail", Group: "Platform", Order: 55, Permission: ReadPermission));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/status", EmailEndpoints.StatusAsync).RequirePermission(ReadPermission);
        group.MapGet("/deliveries", EmailEndpoints.ListDeliveriesAsync).RequirePermission(ReadPermission);
        group.MapGet("/templates", EmailTemplateEndpoints.ListAsync).RequirePermission(ReadPermission);
        group.MapGet("/templates/preview/{previewId}", EmailTemplateEndpoints.PreviewDocument).RequirePermission(ReadPermission);
        group.MapGet("/templates/{key}", EmailTemplateEndpoints.GetAsync).RequirePermission(ReadPermission);
        group.MapPut("/templates/{key}", EmailTemplateEndpoints.SaveAsync).RequirePermission(TemplatesWritePermission).Audited("email.templates.update");
        group.MapPost("/templates/{key}/reset", EmailTemplateEndpoints.ResetAsync).RequirePermission(TemplatesWritePermission).Audited("email.templates.reset");
        group.MapPost("/templates/{key}/preview", EmailTemplateEndpoints.PreviewAsync).RequirePermission(ReadPermission).NotAudited("A preview renders a draft and changes nothing.");
        group.MapPost("/templates/{key}/test", EmailTemplateEndpoints.TestAsync).RequirePermission(TemplatesWritePermission).Audited("email.templates.test");
        group.MapGet("/templates/{key}/versions", EmailTemplateEndpoints.VersionsAsync).RequirePermission(ReadPermission);
        group.MapGet("/templates/{key}/versions/{version:int}", EmailTemplateEndpoints.VersionAsync).RequirePermission(ReadPermission);
        group.MapPost("/test", EmailEndpoints.TestAsync).RequirePermission(WritePermission).Audited("email.test");
    }
}
