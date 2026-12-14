using Atya.Admin.Modules;
using HelpDesk.Data;
using HelpDesk.Tickets;

namespace HelpDesk;

/// <summary>The five pages; the admin UI draws them.</summary>
internal static class HelpDeskPages
{
    public static void Contribute(IAdminContributions contributions)
    {
        ValueFormat status = ValueFormat.Badge(
            (TicketStatus.Open, Tone.Info), (TicketStatus.InProgress, Tone.Warning),
            (TicketStatus.Resolved, Tone.Success), (TicketStatus.Closed, Tone.Neutral));
        ValueFormat priority = ValueFormat.Badge(
            (TicketPriority.Low, Tone.Neutral), (TicketPriority.Normal, Tone.Info),
            (TicketPriority.High, Tone.Warning), (TicketPriority.Urgent, Tone.Danger));

        contributions.Page(AdminPage.List<TicketRow>("helpdesk.tickets", "/tickets", "Tickets", HelpDeskModule.Read)
            .From("/tickets")
            .Column(t => t.Reference, "Number")
            .Column(t => t.Title, "Title")
            .Column(t => t.Status, "Status", status)
            .Column(t => t.Priority, "Priority", priority)
            .Column(t => t.AssigneeId, "Assignee", ValueFormat.User<TicketRow>(t => t.AssigneeName), sortable: false)
            .Column(t => t.DueAt, "Due", ValueFormat.DateTime())
            .Column(t => t.UpdatedAt, "Updated", ValueFormat.DateTime())
            .Search("Search title or number")
            .Filter(t => t.Status, "Status", TicketStatus.All)
            .Filter(t => t.Priority, "Priority", TicketPriority.All)
            .Filter(t => t.AssignedToMe, "Assigned to me")
            .DefaultSort(t => t.UpdatedAt, descending: true)
            .RowLink("/tickets/{id}")
            .Create("New ticket", "/tickets/new", HelpDeskModule.Work));

        contributions.Page(AdminPage.Detail<TicketDetails>("helpdesk.ticket", "/tickets/{id}", "HD-{number} {title}", HelpDeskModule.Read)
            .From("/tickets/{id}")
            .Field(t => t.Status, "Status", status)
            .Field(t => t.Priority, "Priority", priority)
            .Field(t => t.Description, "Description")
            .Field(t => t.ReporterId, "Reporter", ValueFormat.User<TicketDetails>(t => t.ReporterName))
            .Field(t => t.AssigneeId, "Assignee", ValueFormat.User<TicketDetails>(t => t.AssigneeName))
            .Field(t => t.DueAt, "Due", ValueFormat.DateTime())
            .Field(t => t.ResolvedAt, "Resolved", ValueFormat.DateTime())
            .Field(t => t.CreatedAt, "Created", ValueFormat.DateTime())
            .Field(t => t.UpdatedAt, "Updated", ValueFormat.DateTime())
            // A detail page has no button that opens a page of your own, so the way to the comment form is a link field.
            .Field(t => t.AddComment, "Comment", ValueFormat.Link("/tickets/{id}/comments/new"))
            .Action("Assign to me", HttpMethod.Post, "/tickets/{id}/assign-to-me", HelpDeskModule.Work)
            .Action("Resolve", HttpMethod.Post, "/tickets/{id}/resolve", HelpDeskModule.Work)
            .Action("Reopen", HttpMethod.Post, "/tickets/{id}/reopen", HelpDeskModule.Work)
            .Action("Close", HttpMethod.Post, "/tickets/{id}/close", HelpDeskModule.Manage,
                confirm: "Close this ticket?", dangerous: true)
            .Edit("/tickets/{id}/edit", HelpDeskModule.Work)
            .Section("Comments", ListSection.Of<CommentRow>()
                .From("/tickets/{id}/comments")
                .Column(c => c.AuthorId, "Author", ValueFormat.User<CommentRow>(c => c.AuthorName), sortable: false)
                .Column(c => c.CreatedAt, "Date", ValueFormat.DateTime(), sortable: false)
                .Column(c => c.Body, "Text", sortable: false)));

        contributions.Page(AdminPage.Form<TicketInput>("helpdesk.tickets-new", "/tickets/new", "New ticket", HelpDeskModule.Work)
            .Submit(HttpMethod.Post, "/tickets")
            .Field(t => t.Title, "Title", maxLength: TicketLimits.Title)
            .Field(t => t.Description, "Description", maxLength: TicketLimits.Description, multiline: true)
            .Field(t => t.Priority, "Priority", options: TicketPriority.All)
            .AfterSave("/tickets/{id}"));

        contributions.Page(AdminPage.Form<TicketEditInput>("helpdesk.tickets-edit", "/tickets/{id}/edit", "Edit ticket", HelpDeskModule.Work)
            .Load("/tickets/{id}")
            .Submit(HttpMethod.Put, "/tickets/{id}")
            .Field(t => t.Title, "Title", maxLength: TicketLimits.Title)
            .Field(t => t.Description, "Description", maxLength: TicketLimits.Description, multiline: true)
            .Field(t => t.Priority, "Priority", options: TicketPriority.All)
            .Field(t => t.AssigneeEmail, "Assignee email", maxLength: 256,
                description: "Email of the user to assign. Leave empty for nobody.")
            .AfterSave("/tickets/{id}"));

        contributions.Page(AdminPage.Form<CommentInput>("helpdesk.comments-new", "/tickets/{id}/comments/new", "Add comment", HelpDeskModule.Work)
            .Submit(HttpMethod.Post, "/tickets/{id}/comments")
            .Field(c => c.Body, "Comment", maxLength: TicketLimits.Comment, multiline: true)
            .AfterSave("/tickets/{id}"));
    }
}
