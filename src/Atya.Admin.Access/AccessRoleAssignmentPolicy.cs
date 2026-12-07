using System.Security.Claims;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Access;

/// <summary>
/// The rules for giving roles to a user, for modules that do it without the Access endpoints (the Users module's invitations):
/// the caller needs <c>access.roles.assign</c> and rule R4 applies (only roles whose permissions the caller holds).
/// </summary>
internal sealed class AccessRoleAssignmentPolicy(
    UserManager<AdminUser> users,
    RoleManager<AdminRole> roles,
    IAdminPermissionService permissions,
    IAdminManifest manifest) : IAdminRoleAssignmentPolicy
{
    public async Task<IResult?> CheckAssignAsync(ClaimsPrincipal caller, IReadOnlyCollection<AdminRole> roleList, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(roleList);

        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(caller).ConfigureAwait(false);
        if (!granted.Contains(AccessModule.RolesAssignPermission))
        {
            return Results.Forbid();
        }

        AdminUser? user = await users.GetUserAsync(caller).ConfigureAwait(false);
        if (user is null)
        {
            return Results.Forbid();
        }

        bool callerIsSuperAdmin = await users.IsInRoleAsync(user, AdminPermissions.SuperAdminRole).ConfigureAwait(false);
        foreach (AdminRole role in roleList)
        {
            if (!await AccessRules.HoldsRoleAsync(role, callerIsSuperAdmin, granted, roles, manifest).ConfigureAwait(false))
            {
                return AccessRules.RuleViolation(AccessRules.OnlyHeldRoleAssign);
            }
        }

        return null;
    }
}
