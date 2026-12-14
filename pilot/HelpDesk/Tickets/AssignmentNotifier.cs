using Atya.Admin;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using HelpDesk.Data;
using Microsoft.Extensions.Options;

namespace HelpDesk.Tickets;

internal sealed class AssignmentNotifier(IAdminEmailSender sender, IOptions<AdminOptions> options)
{
    public async Task NotifyAsync(Ticket ticket, AdminUser assignee, HttpRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(assignee.Email))
        {
            return;
        }

        // As the platform's own emails do: the configured address, or else the one of the request.
        string baseUrl = string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl)
            ? $"{request.Scheme}://{request.Host}{request.PathBase}"
            : options.Value.PublicBaseUrl.TrimEnd('/');

        await sender.SendAsync(
            new AdminEmail(HelpDeskModule.AssignedTemplate, assignee.Email, UserDirectory.NameOf(assignee), new Dictionary<string, string>
            {
                ["ticketNumber"] = TicketEndpoints.Reference(ticket),
                ["title"] = ticket.Title,
                ["link"] = $"{baseUrl}{AdminEndpointRouteBuilderExtensions.UiPath}/tickets/{ticket.Id}",
            }),
            cancellationToken);
    }
}
