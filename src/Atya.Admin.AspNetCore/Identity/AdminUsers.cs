using System.Security.Claims;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Identity;

/// <summary>A user as a module sees it.</summary>
/// <param name="Id">The user id.</param>
/// <param name="DisplayName">The display name, or the email address when the user has none.</param>
/// <param name="Email">The email address.</param>
/// <param name="IsDisabled">Whether an administrator disabled the account. A temporary lockout does not count.</param>
public sealed record AdminUserInfo(Guid Id, string DisplayName, string? Email, bool IsDisabled);

/// <summary>Looks up the users of the admin, for modules. Scoped.</summary>
public interface IAdminUsers
{
    /// <summary>The largest number of results of <see cref="SearchAsync"/>.</summary>
    public const int MaxSearchResults = 50;

    /// <summary>Gets the id of the signed-in user of the current request, or <see langword="null"/>.</summary>
    Guid? CurrentUserId { get; }

    /// <summary>Finds a user by id.</summary>
    /// <param name="id">The user id.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The user, or <see langword="null"/>.</returns>
    Task<AdminUserInfo?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Finds a user by email address, without case.</summary>
    /// <param name="email">The email address.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The user, or <see langword="null"/>.</returns>
    Task<AdminUserInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>The display names of many users in one query, for example of the rows of a list.</summary>
    /// <param name="ids">The user ids; repeats are fine.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The display name by id. Ids without a user are missing.</returns>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the user holds a permission through their roles, by the rules of <see cref="IAdminPermissionService"/>.
    /// It does not look at whether the account is disabled; see <see cref="AdminUserInfo.IsDisabled"/>.
    /// </summary>
    /// <param name="id">The user id.</param>
    /// <param name="permission">The permission name.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns><see langword="false"/> also when there is no such user.</returns>
    Task<bool> HasPermissionAsync(Guid id, string permission, CancellationToken cancellationToken = default);

    /// <summary>Searches users by display name or email address, ordered by name, for example for a user picker.</summary>
    /// <param name="search">Text the name or address contains, without case; <see langword="null"/> or blank for everybody.</param>
    /// <param name="take">At most this many results, 1 to <see cref="MaxSearchResults"/>.</param>
    /// <param name="permission">When given, only users who hold this permission.</param>
    /// <param name="enabledOnly">Leaves disabled users out.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The users. Empty for a permission that no module declares.</returns>
    Task<IReadOnlyList<AdminUserInfo>> SearchAsync(
        string? search,
        int take = 20,
        string? permission = null,
        bool enabledOnly = true,
        CancellationToken cancellationToken = default);
}

internal sealed class AdminUsers(
    AdminIdentityDbContext db,
    ILookupNormalizer normalizer,
    IAdminPermissionService permissions,
    IAdminManifest manifest,
    IOptions<AdminOptions> options,
    IHttpContextAccessor httpContext) : IAdminUsers
{
    public Guid? CurrentUserId =>
        httpContext.HttpContext?.User is { Identity.IsAuthenticated: true } principal
        && Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out Guid id)
            ? id
            : null;

    public async Task<AdminUserInfo?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        ToInfo(await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken).ConfigureAwait(false));

    public async Task<AdminUserInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        string normalized = normalizer.NormalizeEmail(email.Trim());
        return ToInfo(await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        Guid[] wanted = ids.Distinct().ToArray();
        if (wanted.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }

        List<AdminUser> users = await db.Users.AsNoTracking().Where(u => wanted.Contains(u.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        return users.ToDictionary(u => u.Id, DisplayName);
    }

    public async Task<bool> HasPermissionAsync(Guid id, string permission, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);
        AdminUser? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken).ConfigureAwait(false);
        return user is not null && (await permissions.GetGrantedAsync(user).ConfigureAwait(false)).Contains(permission);
    }

    public async Task<IReadOnlyList<AdminUserInfo>> SearchAsync(
        string? search,
        int take = 20,
        string? permission = null,
        bool enabledOnly = true,
        CancellationToken cancellationToken = default)
    {
        IQueryable<AdminUser> query = db.Users.AsNoTracking();
        if (enabledOnly)
        {
            query = query.Where(u => u.LockoutEnd != DateTimeOffset.MaxValue);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string pattern = AdminSearch.ContainsPattern(search);
            query = query.Where(u =>
                EF.Functions.ILike(u.DisplayName!, pattern, AdminSearch.EscapeCharacter)
                || EF.Functions.ILike(u.Email!, pattern, AdminSearch.EscapeCharacter));
        }

        if (!string.IsNullOrWhiteSpace(permission))
        {
            if (!manifest.Permissions.Any(p => p.Name == permission))
            {
                return [];
            }

            query = Holding(query, permission);
        }

        List<AdminUser> users = await query
            .OrderBy(u => u.DisplayName ?? u.Email)
            .ThenBy(u => u.Id)
            .Take(Math.Clamp(take, 1, IAdminUsers.MaxSearchResults))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return users.Select(u => ToInfo(u)!).ToList();
    }

    // The same rules as AdminPermissionService, as one query: a role grants the permission or the user is a super-admin,
    // and a super-admin who still has to set up a second factor holds nothing at all.
    private IQueryable<AdminUser> Holding(IQueryable<AdminUser> query, string permission)
    {
        string superName = normalizer.NormalizeName(AdminPermissions.SuperAdminRole);
        IQueryable<Guid> superRoles = db.Roles.Where(r => r.NormalizedName == superName).Select(r => r.Id);
        IQueryable<Guid> superAdmins = db.UserRoles.Where(ur => superRoles.Contains(ur.RoleId)).Select(ur => ur.UserId);
        IQueryable<Guid> grantingRoles = db.RoleClaims
            .Where(c => c.ClaimType == AdminPermissions.ClaimType && c.ClaimValue == permission)
            .Select(c => c.RoleId);
        IQueryable<Guid> granted = db.UserRoles.Where(ur => grantingRoles.Contains(ur.RoleId)).Select(ur => ur.UserId);

        query = query.Where(u => granted.Contains(u.Id) || superAdmins.Contains(u.Id));
        if (options.Value.Security.RequireTwoFactorForSuperAdmins)
        {
            query = query.Where(u => !superAdmins.Contains(u.Id)
                || u.TwoFactorEnabled
                || db.Set<IdentityUserPasskey<Guid>>().Any(p => p.UserId == u.Id));
        }

        return query;
    }

    private static AdminUserInfo? ToInfo(AdminUser? user) =>
        user is null ? null : new AdminUserInfo(user.Id, DisplayName(user), user.Email, user.LockoutEnd == DateTimeOffset.MaxValue);

    private static string DisplayName(AdminUser user) =>
        !string.IsNullOrWhiteSpace(user.DisplayName) ? user.DisplayName : user.Email ?? user.UserName ?? user.Id.ToString();
}
