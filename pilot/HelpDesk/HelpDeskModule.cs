using Atya.Admin;
using Atya.Admin.Email;
using Atya.Admin.Modules;
using HelpDesk.Data;
using HelpDesk.Tickets;

namespace HelpDesk;

public sealed class HelpDeskModule : IAdminModule
{
    internal const string Read = "helpdesk.read";
    internal const string Work = "helpdesk.work";
    internal const string Manage = "helpdesk.manage";

    internal const string SlaHoursSetting = "helpdesk.sla.hours";
    internal const string TeamProfileField = "helpdesk.team";
    internal const string AssignedTemplate = "helpdesk.ticket-assigned";

    public AdminModuleDescriptor Descriptor { get; } = new("helpdesk", "Help desk");

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddDbContext<HelpDeskDbContext>((provider, options) =>
            AdminDatabase.Configure(options, provider, HelpDeskDbContext.Schema));
        services.AddSingleton<IAdminModuleDatabase, HelpDeskDatabase>();
        services.AddScoped<UserDirectory>();
        services.AddScoped<AssignmentNotifier>();
        services.AddSingleton(TimeProvider.System);
    }

    public void Contribute(IAdminContributions contributions)
    {
        contributions.Permission(new PermissionDefinition(Read, "View tickets"));
        contributions.Permission(new PermissionDefinition(Work, "Work on tickets"));
        contributions.Permission(new PermissionDefinition(Manage, "Manage tickets", IsDangerous: true));

        contributions.Navigation(new NavigationItem("helpdesk.tickets", "Tickets", "/tickets",
            Icon: "ticket", Group: "Help desk", Permission: Read));

        contributions.Setting(new SettingDefinition(SlaHoursSetting, "Answer within (hours)", SettingType.Integer, 24L,
            Description: "A new ticket is due this many hours after it is created.", Group: "Help desk", Min: 1, Max: 720));

        contributions.ProfileField(new ProfileFieldDefinition(TeamProfileField, "Support team", ProfileFieldType.Choice,
            Options: ["Applications", "Infrastructure", "Service desk"], ShowInList: true, EditableBy: ProfileFieldEditors.Admin));

        contributions.EmailTemplate(new EmailTemplateDefinition(
            AssignedTemplate,
            "Ticket assigned to you",
            "{{ticketNumber}} is assigned to you: {{title}}",
            Html: "<p>Hi {{recipientName}},</p><p>{{ticketNumber}} \"{{title}}\" is assigned to you.</p><p><a href=\"{{link}}\">Open the ticket</a></p>",
            Text: "Hi {{recipientName}},\n\n{{ticketNumber}} \"{{title}}\" is assigned to you.\n\n{{link}}",
            Placeholders: ["ticketNumber", "title", "link"]));

        HelpDeskPages.Contribute(contributions);
    }

    public void MapEndpoints(RouteGroupBuilder group)
    {
        TicketEndpoints.Map(group);
        CommentEndpoints.Map(group);
    }
}
