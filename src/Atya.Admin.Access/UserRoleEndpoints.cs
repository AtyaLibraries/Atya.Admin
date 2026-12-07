using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Access;

internal static class UserRoleEndpoints
{
    internal static async Task<IResult> GetAsync(Guid userId, UserManager<AdminUser> users, RoleManager<AdminRole> roles)
    {
        AdminUser? user = await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false);
        return user is null ? AccessRules.UserNotFound() : Results.Ok(await RolesOfAsync(user, users, roles).ConfigureAwait(false));
    }

    internal static async Task<IResult> EffectivePermissionsAsync(
        Guid userId,
        UserManager<AdminUser> users,
        RoleManager<AdminRole> roles,
        IAdminManifest manifest)
    {
        AdminUser? user = await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return AccessRules.UserNotFound();
        }

        // Same rule as IAdminPermissionService: a super-admin holds every declared permission, otherwise the union of role grants.
        var sources = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (string roleName in await users.GetRolesAsync(user).ConfigureAwait(false))
        {
            if (string.Equals(roleName, AdminPermissions.SuperAdminRole, StringComparison.Ordinal))
            {
                sources = manifest.Permissions.ToDictionary(p => p.Name, _ => new SortedSet<string>(StringComparer.Ordinal) { AdminPermissions.SuperAdminRole }, StringComparer.Ordinal);
                break;
            }

            if (await roles.FindByNameAsync(roleName).ConfigureAwait(false) is not { } role)
            {
                continue;
            }

            (string[] known, _) = await AccessRules.PermissionsOfAsync(role, roles, manifest).ConfigureAwait(false);
            foreach (string permission in known)
            {
                if (!sources.TryGetValue(permission, out SortedSet<string>? set))
                {
                    sources[permission] = set = new SortedSet<string>(StringComparer.Ordinal);
                }

                set.Add(roleName);
            }
        }

        EffectivePermissionResponse[] result = manifest.Permissions
            .Where(p => sources.ContainsKey(p.Name))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => new EffectivePermissionResponse(p.Name, p.DisplayName, p.IsDangerous, sources[p.Name].ToArray()))
            .ToArray();
        return Results.Ok(result);
    }

    internal static async Task<IResult> SetAsync(
        Guid userId,
        SetUserRolesRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        RoleManager<AdminRole> roles,
        IAdminManifest manifest,
        IAdminPermissionService permissions,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return AccessRules.UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);

        if (request.RoleIds is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["roleIds"] = ["Send the list of role ids."] });
        }

        var wanted = new Dictionary<Guid, AdminRole>();
        foreach (Guid roleId in request.RoleIds.Distinct())
        {
            AdminRole? role = await roles.FindByIdAsync(roleId.ToString()).ConfigureAwait(false);
            if (role is null)
            {
                return AccessRules.RoleNotFound();
            }

            wanted[roleId] = role;
        }

        IList<string> currentNames = await users.GetRolesAsync(user).ConfigureAwait(false);
        var current = new List<AdminRole>();
        foreach (string currentName in currentNames)
        {
            if (await roles.FindByNameAsync(currentName).ConfigureAwait(false) is { } role)
            {
                current.Add(role);
            }
        }

        AdminRole[] toAdd = wanted.Values.Where(r => current.All(c => c.Id != r.Id)).ToArray();
        AdminRole[] toRemove = current.Where(c => !wanted.ContainsKey(c.Id)).ToArray();

        if (toAdd.Length == 0 && toRemove.Length == 0)
        {
            return Results.Ok(await RolesOfAsync(user, users, roles).ConfigureAwait(false));
        }

        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Forbid();
        }

        // R5
        if (caller.Id == user.Id)
        {
            return AccessRules.RuleViolation(AccessRules.OwnRoles);
        }

        // R4: only the changed roles are checked.
        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        bool callerIsSuperAdmin = await users.IsInRoleAsync(caller, AdminPermissions.SuperAdminRole).ConfigureAwait(false);
        foreach (AdminRole role in toAdd.Concat(toRemove))
        {
            if (!await AccessRules.HoldsRoleAsync(role, callerIsSuperAdmin, granted, roles, manifest).ConfigureAwait(false))
            {
                return AccessRules.RuleViolation(AccessRules.OnlyHeldRoleAssign);
            }
        }

        // R6
        if (toRemove.Any(AccessRules.IsBuiltIn) && await AccessRules.IsLastEnabledSuperAdminAsync(users, user).ConfigureAwait(false))
        {
            return AccessRules.RuleViolation(AccessRules.LastSuperAdmin);
        }

        if (toRemove.Length > 0)
        {
            IdentityResult removed = await users.RemoveFromRolesAsync(user, toRemove.Select(r => r.Name!)).ConfigureAwait(false);
            if (!removed.Succeeded)
            {
                return AccessRules.Failed(removed);
            }
        }

        if (toAdd.Length > 0)
        {
            IdentityResult added = await users.AddToRolesAsync(user, toAdd.Select(r => r.Name!)).ConfigureAwait(false);
            if (!added.Succeeded)
            {
                return AccessRules.Failed(added);
            }
        }

        if (toAdd.Length > 0)
        {
            audit.Change("rolesAdded", null, toAdd.Select(r => r.Name!).Order(StringComparer.Ordinal).ToArray());
        }

        if (toRemove.Length > 0)
        {
            audit.Change("rolesRemoved", null, toRemove.Select(r => r.Name!).Order(StringComparer.Ordinal).ToArray());
        }

        return Results.Ok(await RolesOfAsync(user, users, roles).ConfigureAwait(false));
    }

    private static async Task<List<RoleRef>> RolesOfAsync(AdminUser user, UserManager<AdminUser> users, RoleManager<AdminRole> roles)
    {
        var result = new List<RoleRef>();
        foreach (string name in await users.GetRolesAsync(user).ConfigureAwait(false))
        {
            if (await roles.FindByNameAsync(name).ConfigureAwait(false) is { } role)
            {
                result.Add(new RoleRef(role.Id, role.Name!, AccessRules.IsBuiltIn(role)));
            }
        }

        return result.OrderBy(r => !r.IsBuiltIn).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
