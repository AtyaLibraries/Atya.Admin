using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Data.Pagination;
using Atya.Errors.Validation.Abstractions;
using Atya.Errors.Validation.Models;
using Atya.Foundation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Atya.Admin.Users;

/// <summary>Counts of <c>GET /summary</c>: enabled + disabled + pending invitations = total (disabled wins over pending).</summary>
public sealed record UserSummaryResponse(int Total, int Enabled, int Disabled, int PendingInvitations);

/// <summary>Counts of <c>GET /security-report</c>.</summary>
public sealed record SecurityReportResponse(int AdminsWithoutTwoFactor, int UnusedAccounts, int LockedAccounts, int UnusedRoles, int UnusedDays);

/// <summary>A user row of a security report section. <paramref name="LockoutEnd"/> is set only for locked accounts.</summary>
public sealed record SecurityUserRow(
    Guid Id,
    string Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset? LockoutEnd);

/// <summary>A role row of the unused-roles section.</summary>
public sealed record SecurityRoleRow(Guid Id, string Name, string? Description);

/// <summary>One page of a security report section.</summary>
public sealed record SecurityPageResponse<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages);

/// <summary>The dashboard numbers and the security report, read from Identity data in the database.</summary>
internal static class UserSecurityEndpoints
{
    internal const int DefaultPageSize = 20;
    internal const string UnknownSection = "Unknown report section.";

    internal const string AdminsWithoutTwoFactor = "admins-without-two-factor";
    internal const string UnusedAccounts = "unused-accounts";
    internal const string LockedAccounts = "locked-accounts";
    internal const string UnusedRoles = "unused-roles";

    internal static async Task<IResult> SummaryAsync(AdminIdentityDbContext db, CancellationToken cancellationToken)
    {
        var row = await db.Users.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Disabled = g.Count(u => u.LockoutEnd == UserMapping.DisabledLockoutEnd),
                Pending = g.Count(u => u.LockoutEnd != UserMapping.DisabledLockoutEnd && u.InvitedAt != null && u.PasswordHash == null),
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        int total = row?.Total ?? 0;
        int off = row?.Disabled ?? 0;
        int pending = row?.Pending ?? 0;
        return Results.Ok(new UserSummaryResponse(total, total - off - pending, off, pending));
    }

    internal static async Task<IResult> ReportAsync(AdminIdentityDbContext db, IAdminSettings settings, TimeProvider time, CancellationToken cancellationToken)
    {
        int days = await settings.GetAsync<int>(UsersModule.UnusedDaysSetting, cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = time.GetUtcNow();
        int admins = await AdminsQuery(db).CountAsync(cancellationToken).ConfigureAwait(false);
        int unused = await UnusedQuery(db, now, days).CountAsync(cancellationToken).ConfigureAwait(false);
        int locked = await LockedQuery(db, now).CountAsync(cancellationToken).ConfigureAwait(false);
        int roles = await UnusedRolesQuery(db).CountAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(new SecurityReportResponse(admins, unused, locked, roles, days));
    }

    internal static async Task<IResult> SectionAsync(
        string section,
        AdminIdentityDbContext db,
        IAdminSettings settings,
        TimeProvider time,
        IValidator<ListUsersQuery> validator,
        CancellationToken cancellationToken,
        int page = PageRequest.DefaultPageNumber,
        int pageSize = DefaultPageSize)
    {
        if (section is not (AdminsWithoutTwoFactor or UnusedAccounts or LockedAccounts or UnusedRoles))
        {
            return Results.Problem(detail: UnknownSection, statusCode: StatusCodes.Status404NotFound, title: "Not found");
        }

        ValidationResult validation = await validator.ValidateAsync(new ListUsersQuery(page, pageSize, null, null, null), cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return Results.ValidationProblem(ValidationMapping.ToErrors(validation));
        }

        PageRequest request = PageRequest.Create(page, pageSize).Value;
        DateTimeOffset now = time.GetUtcNow();

        if (section == UnusedRoles)
        {
            IQueryable<AdminRole> roles = UnusedRolesQuery(db).OrderBy(r => r.Name).ThenBy(r => r.Id);
            int roleTotal = await roles.CountAsync(cancellationToken).ConfigureAwait(false);
            List<SecurityRoleRow> roleRows = await roles
                .Skip((int)request.LongOffset)
                .Take(request.PageSize)
                .Select(r => new SecurityRoleRow(r.Id, r.Name ?? string.Empty, r.Description))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(Page(roleRows, request, roleTotal));
        }

        IQueryable<AdminUser> query;
        switch (section)
        {
            case AdminsWithoutTwoFactor:
                query = AdminsQuery(db).OrderBy(u => u.Email).ThenBy(u => u.Id);
                break;
            case UnusedAccounts:
                int days = await settings.GetAsync<int>(UsersModule.UnusedDaysSetting, cancellationToken).ConfigureAwait(false);
                query = UnusedQuery(db, now, days).OrderBy(u => u.LastSignInAt ?? u.CreatedAt).ThenBy(u => u.Id);
                break;
            default:
                query = LockedQuery(db, now).OrderByDescending(u => u.LockoutEnd).ThenBy(u => u.Id);
                break;
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var users = await query
            .Skip((int)request.LongOffset)
            .Take(request.PageSize)
            .Select(u => new { u.Id, u.Email, u.DisplayName, u.CreatedAt, u.LastSignInAt, u.LockoutEnd })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // One query for the roles of the whole page.
        Guid[] ids = users.Select(u => u.Id).ToArray();
        var memberships = await (from ur in db.UserRoles
                                 join r in db.Roles on ur.RoleId equals r.Id
                                 where ids.Contains(ur.UserId)
                                 select new { ur.UserId, r.Name })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        ILookup<Guid, string> rolesByUser = memberships.ToLookup(m => m.UserId, m => m.Name ?? string.Empty);

        List<SecurityUserRow> rows = users
            .Select(u => new SecurityUserRow(
                u.Id,
                u.Email ?? string.Empty,
                u.DisplayName ?? u.Email ?? string.Empty,
                rolesByUser[u.Id].Order(StringComparer.Ordinal).ToList(),
                u.CreatedAt,
                u.LastSignInAt,
                section == LockedAccounts ? u.LockoutEnd : null))
            .ToList();
        return Results.Ok(Page(rows, request, total));
    }

    private static SecurityPageResponse<T> Page<T>(List<T> items, PageRequest request, int total)
    {
        Result<PagedResult<T>> paged = PagedResult.Create<T>(items, request, total);
        PagedResult<T> result = paged.Value;
        return new SecurityPageResponse<T>(items, result.PageNumber, result.PageSize, result.TotalCount, result.TotalPages);
    }

    /// <summary>Enabled, not a pending invitation, in super-admin or a role that grants admin.access, with neither two-factor nor a passkey.</summary>
    private static IQueryable<AdminUser> AdminsQuery(AdminIdentityDbContext db) =>
        db.Users.AsNoTracking()
            .Where(u => u.LockoutEnd != UserMapping.DisabledLockoutEnd)
            .Where(u => !(u.InvitedAt != null && u.PasswordHash == null))
            .Where(u => !u.TwoFactorEnabled)
            .Where(u => !db.UserPasskeys.Any(p => p.UserId == u.Id))
            .Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId
                && (r.Name == AdminPermissions.SuperAdminRole
                    || db.RoleClaims.Any(c => c.RoleId == r.Id && c.ClaimType == AdminPermissions.ClaimType && c.ClaimValue == AdminPermissions.AdminAccess)))));

    private static IQueryable<AdminUser> UnusedQuery(AdminIdentityDbContext db, DateTimeOffset now, int days)
    {
        DateTimeOffset cutoff = now.AddDays(-days);
        return db.Users.AsNoTracking()
            .Where(u => u.LockoutEnd != UserMapping.DisabledLockoutEnd)
            .Where(u => !(u.InvitedAt != null && u.PasswordHash == null))
            .Where(u => (u.LastSignInAt ?? u.CreatedAt) < cutoff);
    }

    private static IQueryable<AdminUser> LockedQuery(AdminIdentityDbContext db, DateTimeOffset now) =>
        db.Users.AsNoTracking().Where(u => u.LockoutEnd != UserMapping.DisabledLockoutEnd && u.LockoutEnd > now);

    private static IQueryable<AdminRole> UnusedRolesQuery(AdminIdentityDbContext db) =>
        db.Roles.AsNoTracking().Where(r => r.Name != AdminPermissions.SuperAdminRole && !db.UserRoles.Any(ur => ur.RoleId == r.Id));
}
