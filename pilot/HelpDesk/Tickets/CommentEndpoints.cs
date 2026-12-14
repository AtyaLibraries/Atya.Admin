using System.Security.Claims;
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
        Guid id, HelpDeskDbContext db, UserDirectory directory, CancellationToken cancellationToken,
        int? page = null, int? pageSize = null)
    {
        if (!await db.Tickets.AnyAsync(t => t.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        (int pageNumber, int size) = Paged.Clamp(page, pageSize);
        IQueryable<TicketComment> query = db.Comments.AsNoTracking().Where(c => c.TicketId == id);
        int total = await query.CountAsync(cancellationToken);
        List<TicketComment> comments = await query
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Skip((pageNumber - 1) * size).Take(size)
            .ToListAsync(cancellationToken);
        IReadOnlyDictionary<Guid, AdminUser> users =
            await directory.FindAsync(comments.Select(c => c.AuthorId), cancellationToken);

        CommentRow[] items =
        [
            .. comments.Select(c => new CommentRow(
                c.Id, c.AuthorId, users.TryGetValue(c.AuthorId, out AdminUser? author) ? UserDirectory.NameOf(author) : null,
                c.CreatedAt, c.Body)),
        ];
        return Results.Ok(Paged.Of(items, pageNumber, size, total));
    }

    private static async Task<IResult> AddAsync(
        Guid id, CommentInput input, HelpDeskDbContext db, UserDirectory directory, ClaimsPrincipal principal,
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
            AuthorId = directory.CurrentUserId(principal),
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
