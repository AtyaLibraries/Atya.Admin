using Atya.Admin;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using HelpDesk.Data;

namespace HelpDesk.Tickets;

internal sealed class AssignmentNotifier(IAdminEmailSender sender, IAdminLinks links)
{
    public async Task NotifyAsync(Ticket ticket, AdminUserInfo assignee, CancellationToken cancellationToken)
    {
        if (assignee.Email is not { Length: > 0 } address)
        {
            return;
        }

        await sender.SendAsync(
            new AdminEmail(HelpDeskModule.AssignedTemplate, address, assignee.DisplayName, new Dictionary<string, string>
            {
                ["ticketNumber"] = TicketEndpoints.Reference(ticket),
                ["title"] = ticket.Title,
                ["link"] = links.Page($"/tickets/{ticket.Id}"),
            }),
            cancellationToken);
    }
}
