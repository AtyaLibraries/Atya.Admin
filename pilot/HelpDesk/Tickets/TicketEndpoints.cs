using System.Globalization;
using System.Linq.Expressions;
using System.Security.Claims;
using Atya.Admin;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using HelpDesk.Data;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Tickets;

internal static class TicketEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/tickets", ListAsync).RequirePermission(HelpDeskModule.Read);
        group.MapGet("/tickets/{id:guid}", GetAsync).RequirePermission(HelpDeskModule.Read);
        group.MapPost("/tickets", CreateAsync).RequirePermission(HelpDeskModule.Work).Audited("helpdesk.tickets.create");
        group.MapPut("/tickets/{id:guid}", UpdateAsync).RequirePermission(HelpDeskModule.Work).Audited("helpdesk.tickets.update");
        group.MapPost("/tickets/{id:guid}/assign-to-me", AssignToMeAsync)
            .RequirePermission(HelpDeskModule.Work).Audited("helpdesk.tickets.assign");
        group.MapPost("/tickets/{id:guid}/resolve", ResolveAsync)
            .RequirePermission(HelpDeskModule.Work).Audited("helpdesk.tickets.resolve");
        group.MapPost("/tickets/{id:guid}/reopen", ReopenAsync)
            .RequirePermission(HelpDeskModule.Work).Audited("helpdesk.tickets.reopen");
        group.MapPost("/tickets/{id:guid}/close", CloseAsync)
            .RequirePermission(HelpDeskModule.Manage).Audited("helpdesk.tickets.close");
    }

    private static async Task<IResult> ListAsync(
        AdminListQuery list, HelpDeskDbContext db, IAdminUsers users, CancellationToken cancellationToken,
        string? status = null, string? priority = null, bool? assignedToMe = null)
    {
        if (list.Validate("number", "title", "status", "priority", "dueAt", "updatedAt") is { } invalid)
        {
            return invalid;
        }

        Guid me = users.CurrentUserId ?? Guid.Empty;
        IQueryable<Ticket> query = db.Tickets.AsNoTracking();

        if (list.SearchPattern is { } pattern)
        {
            string digits = list.Search!.StartsWith("HD-", StringComparison.OrdinalIgnoreCase) ? list.Search[3..] : list.Search;
            query = int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                ? query.Where(t => t.Number == number || EF.Functions.ILike(t.Title, pattern, AdminSearch.EscapeCharacter))
                : query.Where(t => EF.Functions.ILike(t.Title, pattern, AdminSearch.EscapeCharacter));
        }

        if (!string.IsNullOrEmpty(status))
        {
            query = query.Where(t => t.Status == status);
        }

        if (!string.IsNullOrEmpty(priority))
        {
            query = query.Where(t => t.Priority == priority);
        }

        if (assignedToMe is bool mine)
        {
            query = mine ? query.Where(t => t.AssigneeId == me) : query.Where(t => t.AssigneeId == null || t.AssigneeId != me);
        }

        bool descending = list.Sort is null || list.Descending;
        IOrderedQueryable<Ticket> ordered = list.Sort switch
        {
            "number" => Order(query, t => t.Number, descending),
            "title" => Order(query, t => t.Title, descending),
            // By meaning, not alphabetically.
            "status" => Order(query, t => t.Status == TicketStatus.Open ? 0 : t.Status == TicketStatus.InProgress ? 1 : t.Status == TicketStatus.Resolved ? 2 : 3, descending),
            "priority" => Order(query, t => t.Priority == TicketPriority.Low ? 0 : t.Priority == TicketPriority.Normal ? 1 : t.Priority == TicketPriority.High ? 2 : 3, descending),
            "dueAt" => Order(query, t => t.DueAt, descending),
            _ => Order(query, t => t.UpdatedAt, descending),
        };

        AdminPagedResult<Ticket> page = await ordered.ThenByDescending(t => t.Number).ToPagedResultAsync(list, cancellationToken);
        IReadOnlyDictionary<Guid, string> names =
            await users.GetDisplayNamesAsync(page.Items.Where(t => t.AssigneeId != null).Select(t => t.AssigneeId!.Value), cancellationToken);

        return Results.Ok(page.Map(t => new TicketRow(
            t.Id, t.Number, t.Title, t.Status, t.Priority, t.AssigneeId, Name(names, t.AssigneeId), t.AssigneeId == me,
            t.DueAt, t.UpdatedAt)));
    }

    private static IOrderedQueryable<Ticket> Order<TKey>(IQueryable<Ticket> query, Expression<Func<Ticket, TKey>> key, bool descending) =>
        descending ? query.OrderByDescending(key) : query.OrderBy(key);

    private static string? Name(IReadOnlyDictionary<Guid, string> names, Guid? id) =>
        id is Guid value && names.TryGetValue(value, out string? name) ? name : null;

    private static async Task<IResult> GetAsync(
        Guid id, HelpDeskDbContext db, IAdminUsers users, CancellationToken cancellationToken)
    {
        Ticket? t = await db.Tickets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (t is null)
        {
            return Results.NotFound();
        }

        Guid[] ids = t.AssigneeId is Guid assigneeId ? [t.ReporterId, assigneeId] : [t.ReporterId];
        IReadOnlyDictionary<Guid, string> names = await users.GetDisplayNamesAsync(ids, cancellationToken);
        bool open = t.Status is TicketStatus.Open or TicketStatus.InProgress;

        return Results.Ok(new TicketDetails(
            t.Id, t.Number, t.Title, t.Description, t.Status, t.Priority,
            t.ReporterId, Name(names, t.ReporterId), t.AssigneeId, Name(names, t.AssigneeId),
            t.CreatedAt, t.UpdatedAt, t.DueAt, t.ResolvedAt,
            CanAssignToMe: open && t.AssigneeId != users.CurrentUserId,
            CanResolve: open,
            CanReopen: !open,
            CanClose: t.Status != TicketStatus.Closed));
    }

    private static async Task<IResult> CreateAsync(
        TicketInput input, HelpDeskDbContext db, IAdminUsers users,
        IAdminSettings settings, IAdminAuditContext audit, TimeProvider time, CancellationToken cancellationToken)
    {
        if (Validate(input.Title, input.Description, input.Priority) is IResult invalid)
        {
            return invalid;
        }

        int hours = await settings.GetAsync<int>(HelpDeskModule.SlaHoursSetting, cancellationToken);
        DateTimeOffset now = time.GetUtcNow();
        Ticket ticket = new()
        {
            Id = Guid.CreateVersion7(),
            Title = input.Title.Trim(),
            Description = input.Description.Trim(),
            Status = TicketStatus.Open,
            Priority = input.Priority,
            ReporterId = users.CurrentUserId ?? throw new InvalidOperationException("No signed-in user."),
            CreatedAt = now,
            UpdatedAt = now,
            DueAt = now.AddHours(hours),
        };
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync(cancellationToken);

        Target(audit, ticket);
        audit.Change("priority", null, ticket.Priority);
        return Results.Created($"/api/admin/helpdesk/tickets/{ticket.Id}", new TicketCreated(ticket.Id, ticket.Number));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, TicketEditInput input, HelpDeskDbContext db, IAdminUsers users, AssignmentNotifier notifier,
        IAdminPermissionService permissions, ClaimsPrincipal principal, IAdminAuditContext audit, TimeProvider time,
        CancellationToken cancellationToken)
    {
        Ticket? ticket = await db.Tickets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return Results.NotFound();
        }

        Target(audit, ticket);
        if (Validate(input.Title, input.Description, input.Priority) is IResult invalid)
        {
            return invalid;
        }

        Guid me = users.CurrentUserId ?? Guid.Empty;
        AdminUserInfo? assignee = null;
        bool reassigned = input.AssigneeId != ticket.AssigneeId;
        if (reassigned && input.AssigneeId is Guid assigneeId)
        {
            assignee = await users.FindByIdAsync(assigneeId, cancellationToken);
            if (assignee is not { IsDisabled: false }
                || !await users.HasPermissionAsync(assigneeId, HelpDeskModule.Work, cancellationToken))
            {
                return Problems.Invalid("assigneeId", "Choose an active user who can work on tickets.");
            }
        }

        if (reassigned)
        {
            if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed)
            {
                return Problems.Conflict($"A {ticket.Status} ticket cannot be assigned. Reopen it first.");
            }

            // Taking a free ticket or giving up your own needs no more than working on tickets.
            bool othersInvolved = (input.AssigneeId is Guid next && next != me) || (ticket.AssigneeId is Guid current && current != me);
            if (othersInvolved && !await permissions.HasAsync(principal, HelpDeskModule.Manage))
            {
                return Problems.Forbidden("Assigning tickets to or from someone else needs \"Manage tickets\".");
            }

            AdminUserInfo? previous = ticket.AssigneeId is Guid previousId ? await users.FindByIdAsync(previousId, cancellationToken) : null;
            audit.Change("assignee", previous?.Email, assignee?.Email);
            Assign(ticket, input.AssigneeId);
        }

        string title = input.Title.Trim();
        if (ticket.Title != title)
        {
            audit.Change("title", ticket.Title, title);
            ticket.Title = title;
        }

        string description = input.Description.Trim();
        if (ticket.Description != description)
        {
            audit.Note("The description changed.");
            ticket.Description = description;
        }

        if (ticket.Priority != input.Priority)
        {
            audit.Change("priority", ticket.Priority, input.Priority);
            ticket.Priority = input.Priority;
        }

        if (await SaveAsync(db, ticket, time, cancellationToken) is IResult conflict)
        {
            return conflict;
        }

        if (reassigned && assignee is not null && assignee.Id != me)
        {
            await notifier.NotifyAsync(ticket, assignee, cancellationToken);
        }

        return Results.NoContent();
    }

    private static Task<IResult> AssignToMeAsync(
        Guid id, HelpDeskDbContext db, IAdminUsers users, IAdminAuditContext audit,
        TimeProvider time, CancellationToken cancellationToken)
    {
        Guid me = users.CurrentUserId ?? Guid.Empty;
        return ActAsync(id, db, audit, time, ticket =>
        {
            if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed)
            {
                return $"A {ticket.Status} ticket cannot be assigned. Reopen it first.";
            }

            if (ticket.AssigneeId == me)
            {
                return "This ticket is already assigned to you.";
            }

            audit.Change("assignee", ticket.AssigneeId, me);
            Assign(ticket, me);
            return null;
        }, cancellationToken);
    }

    private static Task<IResult> ResolveAsync(
        Guid id, HelpDeskDbContext db, IAdminAuditContext audit, TimeProvider time, CancellationToken cancellationToken) =>
        ActAsync(id, db, audit, time, ticket =>
        {
            if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed)
            {
                return $"This ticket is already {ticket.Status}.";
            }

            SetStatus(audit, ticket, TicketStatus.Resolved);
            ticket.ResolvedAt = time.GetUtcNow();
            return null;
        }, cancellationToken);

    private static Task<IResult> ReopenAsync(
        Guid id, HelpDeskDbContext db, IAdminAuditContext audit, TimeProvider time, CancellationToken cancellationToken) =>
        ActAsync(id, db, audit, time, ticket =>
        {
            if (ticket.Status is not (TicketStatus.Resolved or TicketStatus.Closed))
            {
                return "Only a resolved or closed ticket can be reopened.";
            }

            SetStatus(audit, ticket, ticket.AssigneeId is null ? TicketStatus.Open : TicketStatus.InProgress);
            ticket.ResolvedAt = null;
            return null;
        }, cancellationToken);

    private static Task<IResult> CloseAsync(
        Guid id, HelpDeskDbContext db, IAdminAuditContext audit, TimeProvider time, CancellationToken cancellationToken) =>
        ActAsync(id, db, audit, time, ticket =>
        {
            if (ticket.Status == TicketStatus.Closed)
            {
                return "This ticket is already closed.";
            }

            SetStatus(audit, ticket, TicketStatus.Closed);
            return null;
        }, cancellationToken);

    /// <summary>A status action: <paramref name="apply"/> changes the ticket, or says why it may not.</summary>
    private static async Task<IResult> ActAsync(
        Guid id, HelpDeskDbContext db, IAdminAuditContext audit, TimeProvider time, Func<Ticket, string?> apply,
        CancellationToken cancellationToken)
    {
        Ticket? ticket = await db.Tickets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return Results.NotFound();
        }

        Target(audit, ticket);
        if (apply(ticket) is string refusal)
        {
            return Problems.Conflict(refusal);
        }

        return await SaveAsync(db, ticket, time, cancellationToken) ?? Results.NoContent();
    }

    private static async Task<IResult?> SaveAsync(
        HelpDeskDbContext db, Ticket ticket, TimeProvider time, CancellationToken cancellationToken)
    {
        ticket.UpdatedAt = time.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("The ticket was changed by someone else. Reload and try again.");
        }
    }

    public static string Reference(Ticket ticket) => string.Create(CultureInfo.InvariantCulture, $"HD-{ticket.Number}");

    public static void Target(IAdminAuditContext audit, Ticket ticket) =>
        audit.Target("ticket", ticket.Id.ToString(), Reference(ticket));

    private static void Assign(Ticket ticket, Guid? assigneeId)
    {
        ticket.AssigneeId = assigneeId;
        if (assigneeId is not null && ticket.Status == TicketStatus.Open)
        {
            ticket.Status = TicketStatus.InProgress;
        }
        else if (assigneeId is null && ticket.Status == TicketStatus.InProgress)
        {
            ticket.Status = TicketStatus.Open;
        }
    }

    private static void SetStatus(IAdminAuditContext audit, Ticket ticket, string status)
    {
        audit.Change("status", ticket.Status, status);
        ticket.Status = status;
    }

    private static IResult? Validate(string? title, string? description, string? priority)
    {
        Dictionary<string, string[]> errors = [];
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > TicketLimits.Title || title.Trim().Any(char.IsControl))
        {
            errors["title"] = [$"Enter a title of up to {TicketLimits.Title} characters on one line."];
        }

        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length > TicketLimits.Description)
        {
            errors["description"] = [$"Enter a description of up to {TicketLimits.Description} characters."];
        }

        if (!TicketPriority.All.Contains(priority))
        {
            errors["priority"] = ["Choose a priority."];
        }

        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }
}
