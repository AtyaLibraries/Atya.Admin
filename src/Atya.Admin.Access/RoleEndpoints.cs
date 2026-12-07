using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Access;

internal static class RoleEndpoints
{
    internal static async Task<IResult> ListAsync(RoleManager<AdminRole> roles, UserManager<AdminUser> users, IAdminManifest manifest)
    {
        List<AdminRole> all = roles.Roles.ToList();
        var items = new List<RoleResponse>(all.Count);
        foreach (AdminRole role in all.OrderBy(r => !AccessRules.IsBuiltIn(r)).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            items.Add(await ToResponseAsync(role, roles, users, manifest).ConfigureAwait(false));
        }

        return Results.Ok(items);
    }

    internal static async Task<IResult> GetAsync(Guid id, RoleManager<AdminRole> roles, UserManager<AdminUser> users, IAdminManifest manifest)
    {
        AdminRole? role = await roles.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        return role is null ? AccessRules.RoleNotFound() : Results.Ok(await ToResponseAsync(role, roles, users, manifest).ConfigureAwait(false));
    }

    internal static async Task<IResult> CreateAsync(
        CreateRoleRequest request,
        ClaimsPrincipal principal,
        RoleManager<AdminRole> roles,
        UserManager<AdminUser> users,
        IAdminManifest manifest,
        IAdminPermissionService permissions,
        IAdminAuditContext audit)
    {
        string name = request.Name?.Trim() ?? string.Empty;
        string[] requested = Distinct(request.Permissions);
        string? description = NormalizeDescription(request.Description);

        IResult? invalid = await ValidateAsync(name, null, requested, description, roles, manifest).ConfigureAwait(false);
        if (invalid is not null)
        {
            return invalid;
        }

        // R1: every permission of a new role is an addition.
        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        if (AccessRules.CheckHeldPermissions(granted, requested, []) is { } notHeld)
        {
            return AccessRules.RuleViolation(notHeld);
        }

        audit.Target("role", null, name);
        var role = new AdminRole { Name = name, Description = description };
        IdentityResult created = await roles.CreateAsync(role).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            return AccessRules.Failed(created);
        }

        audit.Target("role", role.Id.ToString(), name);
        audit.Change("name", null, name);
        if (description is not null)
        {
            audit.Change("description", null, description);
        }

        if (requested.Length > 0)
        {
            audit.Change("permissionsAdded", null, requested);
        }

        foreach (string permission in requested)
        {
            IdentityResult added = await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission)).ConfigureAwait(false);
            if (!added.Succeeded)
            {
                return AccessRules.Failed(added);
            }
        }

        // Reload so the response carries the stamp as stored.
        AdminRole stored = (await roles.FindByIdAsync(role.Id.ToString()).ConfigureAwait(false))!;
        return Results.Created($"/api/admin/access/roles/{role.Id}", await ToResponseAsync(stored, roles, users, manifest).ConfigureAwait(false));
    }

    internal static async Task<IResult> UpdateAsync(
        Guid id,
        UpdateRoleRequest request,
        ClaimsPrincipal principal,
        RoleManager<AdminRole> roles,
        UserManager<AdminUser> users,
        IAdminManifest manifest,
        IAdminPermissionService permissions,
        IAdminAuditContext audit)
    {
        AdminRole? role = await roles.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (role is null)
        {
            return AccessRules.RoleNotFound();
        }

        audit.Target("role", role.Id.ToString(), role.Name);

        // R3
        if (AccessRules.IsBuiltIn(role))
        {
            return AccessRules.RuleViolation(AccessRules.BuiltInRole);
        }

        if (!string.Equals(request.ConcurrencyStamp, role.ConcurrencyStamp, StringComparison.Ordinal))
        {
            return AccessRules.ConflictResult();
        }

        string name = request.Name?.Trim() ?? string.Empty;
        string[] requested = Distinct(request.Permissions);
        string? description = NormalizeDescription(request.Description);

        // R8, R9
        IResult? invalid = await ValidateAsync(name, role.Id, requested, description, roles, manifest).ConfigureAwait(false);
        if (invalid is not null)
        {
            return invalid;
        }

        (string[] known, string[] unknown) = await AccessRules.PermissionsOfAsync(role, roles, manifest).ConfigureAwait(false);
        string[] addedPermissions = requested.Except(known, StringComparer.Ordinal).ToArray();
        string[] removedPermissions = known.Except(requested, StringComparer.Ordinal).ToArray(); // stale claims are dropped without an R1 check
        bool renamed = !string.Equals(name, role.Name, StringComparison.Ordinal);

        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Forbid();
        }

        // R2: renaming needs every permission of the role.
        if (renamed && !await AccessRules.HoldsRoleAsync(role, await IsSuperAdminAsync(users, caller).ConfigureAwait(false), granted, roles, manifest).ConfigureAwait(false))
        {
            return AccessRules.RuleViolation(AccessRules.OnlyHeldRoleChange);
        }

        // R1
        if (AccessRules.CheckHeldPermissions(granted, addedPermissions, removedPermissions) is { } notHeld)
        {
            return AccessRules.RuleViolation(notHeld);
        }

        // R7
        if (removedPermissions.Length > 0
            && await AccessRules.CheckOwnAdminAccessAsync(caller, role, requested, users, roles).ConfigureAwait(false) is { } lockout)
        {
            return AccessRules.RuleViolation(lockout);
        }

        // UpdateAsync always runs: it also changes the concurrency stamp, which claim changes alone do not.
        string? oldName = role.Name;
        string? oldDescription = role.Description;
        role.Name = name;
        role.Description = description;
        IdentityResult updated = await roles.UpdateAsync(role).ConfigureAwait(false);
        if (!updated.Succeeded)
        {
            return updated.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
                ? AccessRules.ConflictResult()
                : AccessRules.Failed(updated);
        }

        foreach (string permission in removedPermissions.Concat(unknown))
        {
            IdentityResult removed = await roles.RemoveClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission)).ConfigureAwait(false);
            if (!removed.Succeeded)
            {
                return AccessRules.Failed(removed);
            }
        }

        foreach (string permission in addedPermissions)
        {
            IdentityResult added = await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission)).ConfigureAwait(false);
            if (!added.Succeeded)
            {
                return AccessRules.Failed(added);
            }
        }

        audit.Target("role", role.Id.ToString(), name);
        if (renamed)
        {
            audit.Change("name", oldName, name);
        }

        if (!string.Equals(oldDescription, description, StringComparison.Ordinal))
        {
            audit.Change("description", oldDescription, description);
        }

        if (addedPermissions.Length > 0)
        {
            audit.Change("permissionsAdded", null, addedPermissions);
        }

        if (removedPermissions.Length > 0)
        {
            audit.Change("permissionsRemoved", null, removedPermissions);
        }

        AdminRole stored = (await roles.FindByIdAsync(id.ToString()).ConfigureAwait(false))!;
        return Results.Ok(await ToResponseAsync(stored, roles, users, manifest).ConfigureAwait(false));
    }

    internal static async Task<IResult> DuplicateAsync(
        Guid id,
        DuplicateRoleRequest request,
        ClaimsPrincipal principal,
        RoleManager<AdminRole> roles,
        UserManager<AdminUser> users,
        IAdminManifest manifest,
        IAdminPermissionService permissions,
        IAdminAuditContext audit)
    {
        AdminRole? source = await roles.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (source is null)
        {
            return AccessRules.RoleNotFound();
        }

        audit.Target("role", source.Id.ToString(), source.Name);

        // R3
        if (AccessRules.IsBuiltIn(source))
        {
            return AccessRules.RuleViolation(AccessRules.BuiltInRole);
        }

        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Forbid();
        }

        // R2: copying a role hands out all of its permissions.
        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        if (!await AccessRules.HoldsRoleAsync(source, await IsSuperAdminAsync(users, caller).ConfigureAwait(false), granted, roles, manifest).ConfigureAwait(false))
        {
            return AccessRules.RuleViolation(AccessRules.OnlyHeldRoleChange);
        }

        // R9
        string name = request.Name?.Trim() ?? string.Empty;
        if (await AccessRules.ValidateNameAsync(name, null, roles).ConfigureAwait(false) is { } nameError)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["name"] = [nameError] });
        }

        // Stale claims are not copied.
        (string[] known, _) = await AccessRules.PermissionsOfAsync(source, roles, manifest).ConfigureAwait(false);
        var copy = new AdminRole { Name = name, Description = source.Description };
        IdentityResult created = await roles.CreateAsync(copy).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            return AccessRules.Failed(created);
        }

        audit.Target("role", copy.Id.ToString(), name);
        audit.Note($"Duplicated from role '{source.Name}'");

        foreach (string permission in known)
        {
            IdentityResult added = await roles.AddClaimAsync(copy, new Claim(AdminPermissions.ClaimType, permission)).ConfigureAwait(false);
            if (!added.Succeeded)
            {
                return AccessRules.Failed(added);
            }
        }

        AdminRole stored = (await roles.FindByIdAsync(copy.Id.ToString()).ConfigureAwait(false))!;
        return Results.Created($"/api/admin/access/roles/{copy.Id}", await ToResponseAsync(stored, roles, users, manifest).ConfigureAwait(false));
    }

    internal static async Task<IResult> DeleteAsync(
        Guid id,
        ClaimsPrincipal principal,
        RoleManager<AdminRole> roles,
        UserManager<AdminUser> users,
        IAdminManifest manifest,
        IAdminPermissionService permissions,
        IAdminAuditContext audit)
    {
        AdminRole? role = await roles.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (role is null)
        {
            return AccessRules.RoleNotFound();
        }

        audit.Target("role", role.Id.ToString(), role.Name);

        // R3
        if (AccessRules.IsBuiltIn(role))
        {
            return AccessRules.RuleViolation(AccessRules.BuiltInRole);
        }

        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Forbid();
        }

        // R2
        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        if (!await AccessRules.HoldsRoleAsync(role, await IsSuperAdminAsync(users, caller).ConfigureAwait(false), granted, roles, manifest).ConfigureAwait(false))
        {
            return AccessRules.RuleViolation(AccessRules.OnlyHeldRoleChange);
        }

        // R7 (applied to deleting a role you hold: it removes the role's permissions from you).
        if (await AccessRules.CheckOwnAdminAccessAsync(caller, role, null, users, roles).ConfigureAwait(false) is { } lockout)
        {
            return AccessRules.RuleViolation(lockout);
        }

        // The role's claims and user assignments are removed with it (cascade).
        IdentityResult deleted = await roles.DeleteAsync(role).ConfigureAwait(false);
        return deleted.Succeeded ? Results.NoContent() : AccessRules.Failed(deleted);
    }

    internal static async Task<RoleResponse> ToResponseAsync(AdminRole role, RoleManager<AdminRole> roles, UserManager<AdminUser> users, IAdminManifest manifest)
    {
        (string[] known, string[] unknown) = await AccessRules.PermissionsOfAsync(role, roles, manifest).ConfigureAwait(false);
        int userCount = (await users.GetUsersInRoleAsync(role.Name!).ConfigureAwait(false)).Count;
        return new RoleResponse(role.Id, role.Name!, AccessRules.IsBuiltIn(role), AccessRules.IsBuiltIn(role) ? AccessRules.BuiltInDescription : role.Description, known, unknown, userCount, role.ConcurrencyStamp ?? string.Empty);
    }

    private static string[] Distinct(string[]? permissions) =>
        (permissions ?? []).Select(p => p?.Trim() ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    private static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    private static async Task<IResult?> ValidateAsync(string name, Guid? selfId, string[] requested, string? description, RoleManager<AdminRole> roles, IAdminManifest manifest)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (await AccessRules.ValidateNameAsync(name, selfId, roles).ConfigureAwait(false) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        if (description is { Length: > AccessRules.MaxDescriptionLength })
        {
            errors["description"] = [AccessRules.DescriptionTooLong];
        }

        string[] unknownErrors = AccessRules.UnknownPermissionErrors(requested, manifest);
        if (unknownErrors.Length > 0)
        {
            errors["permissions"] = unknownErrors;
        }

        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }

    private static async Task<bool> IsSuperAdminAsync(UserManager<AdminUser> users, AdminUser user) =>
        await users.IsInRoleAsync(user, AdminPermissions.SuperAdminRole).ConfigureAwait(false);
}
