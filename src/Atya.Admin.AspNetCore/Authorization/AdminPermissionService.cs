using System.Security.Claims;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Authorization;

/// <summary>
/// Computes which permissions a user holds: the union of their roles' grants,
/// or every declared permission for members of <see cref="AdminPermissions.SuperAdminRole"/>.
/// With <c>Admin:Security:RequireTwoFactorForSuperAdmins</c> on, a super-admin without two-factor sign-in or a passkey holds nothing.
/// </summary>
public interface IAdminPermissionService
{
    /// <summary>Gets the permissions of the signed-in user; empty for anonymous users.</summary>
    /// <param name="principal">The current principal.</param>
    /// <returns>The granted permission names.</returns>
    Task<IReadOnlySet<string>> GetGrantedAsync(ClaimsPrincipal principal);

    /// <summary>Gets the permissions of a user.</summary>
    /// <param name="user">The user.</param>
    /// <returns>The granted permission names.</returns>
    Task<IReadOnlySet<string>> GetGrantedAsync(AdminUser user);

    /// <summary>Checks one permission of the signed-in user.</summary>
    /// <param name="principal">The current principal.</param>
    /// <param name="permission">The permission name.</param>
    /// <returns><see langword="true"/> when granted.</returns>
    Task<bool> HasAsync(ClaimsPrincipal principal, string permission);

    /// <summary>
    /// Tells whether the user is held back until they set up two-factor sign-in or a passkey:
    /// <c>Admin:Security:RequireTwoFactorForSuperAdmins</c> is on, the user is a super-admin and has neither.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns><see langword="true"/> when the user has no permissions for that reason.</returns>
    Task<bool> IsTwoFactorSetupRequiredAsync(AdminUser user);
}

/// <summary>Scoped: results are cached for the lifetime of one request.</summary>
internal sealed class AdminPermissionService(
    UserManager<AdminUser> users,
    RoleManager<AdminRole> roles,
    IAdminManifest manifest,
    IOptions<AdminOptions> options) : IAdminPermissionService
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();
    private readonly Dictionary<Guid, IReadOnlySet<string>> cache = [];

    public async Task<IReadOnlySet<string>> GetGrantedAsync(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.Identity?.IsAuthenticated != true)
        {
            return None;
        }

        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        return user is null ? None : await GetGrantedAsync(user).ConfigureAwait(false);
    }

    public async Task<IReadOnlySet<string>> GetGrantedAsync(AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (cache.TryGetValue(user.Id, out IReadOnlySet<string>? cached))
        {
            return cached;
        }

        IList<string> roleNames = await users.GetRolesAsync(user).ConfigureAwait(false);
        HashSet<string> granted;

        if (roleNames.Contains(AdminPermissions.SuperAdminRole, StringComparer.Ordinal))
        {
            if (options.Value.Security.RequireTwoFactorForSuperAdmins && !await HasSecondFactorAsync(user).ConfigureAwait(false))
            {
                cache[user.Id] = None;
                return None;
            }

            granted = manifest.Permissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        }
        else
        {
            // Only declared permissions count: a stale claim (its module was removed) authorizes nothing.
            HashSet<string> declared = manifest.Permissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            granted = new HashSet<string>(StringComparer.Ordinal);
            foreach (string roleName in roleNames)
            {
                AdminRole? role = await roles.FindByNameAsync(roleName).ConfigureAwait(false);
                if (role is null)
                {
                    continue;
                }

                foreach (Claim claim in await roles.GetClaimsAsync(role).ConfigureAwait(false))
                {
                    if (claim.Type == AdminPermissions.ClaimType && declared.Contains(claim.Value))
                    {
                        granted.Add(claim.Value);
                    }
                }
            }
        }

        cache[user.Id] = granted;
        return granted;
    }

    public async Task<bool> IsTwoFactorSetupRequiredAsync(AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return options.Value.Security.RequireTwoFactorForSuperAdmins
            && await users.IsInRoleAsync(user, AdminPermissions.SuperAdminRole).ConfigureAwait(false)
            && !await HasSecondFactorAsync(user).ConfigureAwait(false);
    }

    private async Task<bool> HasSecondFactorAsync(AdminUser user) =>
        await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false)
        || (users.SupportsUserPasskey && (await users.GetPasskeysAsync(user).ConfigureAwait(false)).Count > 0);

    public async Task<bool> HasAsync(ClaimsPrincipal principal, string permission) =>
        (await GetGrantedAsync(principal).ConfigureAwait(false)).Contains(permission);
}
