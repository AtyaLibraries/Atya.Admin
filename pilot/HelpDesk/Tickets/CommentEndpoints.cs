using Atya.Admin;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using HelpDesk.Data;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Tickets;

internal static class CommentEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/tickets/{id:guid}/comments", ListAsync).RequirePermission(HelpDeskModule.Read);
        group.MapPost("/tickets/{id:guid}/comments", AddAsync)
            .RequirePermission(HelpDeskModule.Work).Audited("helpdesk.comments.add");
    }

    private static async Task<IResult> ListAsync(
        Guid id, AdminListQuery list, HelpDeskDbContext db, IAdminUsers users, CancellationToken cancellationToken)
    {
        if (!await db.Tickets.AnyAsync(t => t.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        AdminPagedResult<TicketComment> page = await db.Comments.AsNoTracking()
            .Where(c => c.TicketId == id)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .ToPagedResultAsync(list, cancellationToken);
        IReadOnlyDictionary<Guid, string> names =
            await users.GetDisplayNamesAsync(page.Items.Select(c => c.AuthorId), cancellationToken);

        return Results.Ok(page.Map(c => new CommentRow(
            c.Id, c.AuthorId, names.TryGetValue(c.AuthorId, out string? name) ? name : null, c.CreatedAt, c.Body)));
    }

    private static async Task<IResult> AddAsync(
        Guid id, CommentInput input, HelpDeskDbContext db, IAdminUsers users,
        IAdminAuditContext audit, TimeProvider time, CancellationToken cancellationToken)
    {
        Ticket? ticket = await db.Tickets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return Results.NotFound();
        }

        TicketEndpoints.Target(audit, ticket);
        string body = input.Body?.Trim() ?? string.Empty;
        if (body.Length is 0 or > TicketLimits.Comment)
        {
            return Problems.Invalid("body", $"Enter a comment of up to {TicketLimits.Comment} characters.");
        }

        DateTimeOffset now = time.GetUtcNow();
        db.Comments.Add(new TicketComment
        {
            Id = Guid.CreateVersion7(),
            TicketId = id,
            AuthorId = users.CurrentUserId ?? throw new InvalidOperationException("No signed-in user."),
            Body = body,
            CreatedAt = now,
        });
        ticket.UpdatedAt = now;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("The ticket was changed by someone else. Try again.");
        }

        return Results.NoContent();
    }
}
