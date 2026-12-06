using System.Security.Claims;
using System.Text.RegularExpressions;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Access;

/// <summary>
/// The anti-escalation rules R1–R9 of Step 5 (docs/steps/step-5-roles.md), implemented once and used by the endpoints.
/// Rule methods return the error text, or <see langword="null"/> when the change is allowed.
/// </summary>
internal static partial class AccessRules
{
    internal const int MaxRoleNameLength = 64;

    internal const string OnlyHeldPermissionsPrefix = "You can only grant or remove permissions you hold: ";
    internal const string OnlyHeldRoleChange = "You can only change roles whose permissions you all hold.";
    internal const string BuiltInRole = "The built-in super-admin role cannot be changed.";
    internal const string OnlyHeldRoleAssign = "You can only assign or remove roles whose permissions you all hold.";
    internal const string OwnRoles = "You cannot change your own roles.";
    internal const string LastSuperAdmin = "At least one enabled super-admin must remain.";
    internal const string OwnAdminAccess = "This change would remove your own admin access.";
    internal const string Conflict = "Someone else changed this role. Reload and try again.";
    internal const int MaxDescriptionLength = 256;
    internal const string BuiltInDescription = "Built-in role that holds every permission.";
    internal const string DescriptionTooLong = "Description must be at most 256 characters.";
    internal const string NameRequired = "Enter a role name.";
    internal const string NameTooLong = "Role name must be at most 64 characters.";
    internal const string NameCharacters = "Use only letters, digits, spaces, - and _.";
    internal const string NameTaken = "A role with this name already exists.";

    internal static bool IsBuiltIn(AdminRole role) =>
        string.Equals(role.Name, AdminPermissions.SuperAdminRole, StringComparison.Ordinal);

    /// <summary>R9: validates a role name; <paramref name="selfId"/> is the role being renamed, if any. Names the problem or returns null.</summary>
    internal static async Task<string?> ValidateNameAsync(string trimmedName, Guid? selfId, RoleManager<AdminRole> roles)
    {
        if (trimmedName.Length == 0)
        {
            return NameRequired;
        }

        if (trimmedName.Length > MaxRoleNameLength)
        {
            return NameTooLong;
        }

        if (!NamePattern().IsMatch(trimmedName))
        {
            return NameCharacters;
        }

        // FindByNameAsync is case-insensitive, and "super-admin" always exists, so it is reserved too.
        AdminRole? existing = await roles.FindByNameAsync(trimmedName).ConfigureAwait(false);
        return existing is not null && existing.Id != selfId ? NameTaken : null;
    }

    /// <summary>R8: one error per requested permission that no module declares.</summary>
    internal static string[] UnknownPermissionErrors(IEnumerable<string> requested, IAdminManifest manifest)
    {
        HashSet<string> declared = DeclaredPermissions(manifest);
        return requested.Where(p => !declared.Contains(p)).Select(p => $"Unknown permission: {p}.").ToArray();
    }

    /// <summary>R1: every added or removed permission must be held by the caller.</summary>
    internal static string? CheckHeldPermissions(IReadOnlySet<string> granted, IEnumerable<string> added, IEnumerable<string> removed)
    {
        string[] missing = added.Concat(removed).Where(p => !granted.Contains(p)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return missing.Length == 0 ? null : OnlyHeldPermissionsPrefix + string.Join(", ", missing) + ".";
    }

    /// <summary>R2 and R4: the caller must hold every permission of the role (for super-admin: be a super-admin, see <see cref="HoldsRoleAsync"/>).</summary>
    internal static async Task<bool> HoldsRoleAsync(
        AdminRole role,
        bool callerIsSuperAdmin,
        IReadOnlySet<string> granted,
        RoleManager<AdminRole> roles,
        IAdminManifest manifest)
    {
        if (IsBuiltIn(role))
        {
            return callerIsSuperAdmin;
        }

        (string[] known, _) = await PermissionsOfAsync(role, roles, manifest).ConfigureAwait(false);
        return known.All(granted.Contains);
    }

    /// <summary>
    /// R7: the permissions the caller would hold after <paramref name="role"/> is changed to <paramref name="newPermissions"/>
    /// (or deleted, when null) must still include <c>admin.access</c>. Only matters when the caller holds the role.
    /// </summary>
    internal static async Task<string?> CheckOwnAdminAccessAsync(
        AdminUser caller,
        AdminRole role,
        IReadOnlyCollection<string>? newPermissions,
        UserManager<AdminUser> users,
        RoleManager<AdminRole> roles)
    {
        IList<string> callerRoles = await users.GetRolesAsync(caller).ConfigureAwait(false);
        if (!callerRoles.Contains(role.Name!, StringComparer.Ordinal) || callerRoles.Contains(AdminPermissions.SuperAdminRole, StringComparer.Ordinal))
        {
            return null;
        }

        var after = new HashSet<string>(newPermissions ?? [], StringComparer.Ordinal);
        foreach (string name in callerRoles.Where(n => !string.Equals(n, role.Name, StringComparison.Ordinal)))
        {
            AdminRole? other = await roles.FindByNameAsync(name).ConfigureAwait(false);
            if (other is not null)
            {
                foreach (Claim claim in await roles.GetClaimsAsync(other).ConfigureAwait(false))
                {
                    if (claim.Type == AdminPermissions.ClaimType)
                    {
                        after.Add(claim.Value);
                    }
                }
            }
        }

        return after.Contains(AdminPermissions.AdminAccess) ? null : OwnAdminAccess;
    }

    /// <summary>
    /// R6: true when <paramref name="user"/> is an enabled super-admin and no other enabled super-admin exists.
    /// Same logic as the Users module's Step 4 rule; the Access module does not depend on Users.
    /// </summary>
    internal static async Task<bool> IsLastEnabledSuperAdminAsync(UserManager<AdminUser> users, AdminUser user)
    {
        if (IsDisabled(user) || !await users.IsInRoleAsync(user, AdminPermissions.SuperAdminRole).ConfigureAwait(false))
        {
            return false;
        }

        IList<AdminUser> superAdmins = await users.GetUsersInRoleAsync(AdminPermissions.SuperAdminRole).ConfigureAwait(false);
        return !superAdmins.Any(u => u.Id != user.Id && !IsDisabled(u));
    }

    /// <summary>The declared permissions of a role, split from stale claims; both sorted. Super-admin holds every declared permission.</summary>
    internal static async Task<(string[] Known, string[] Unknown)> PermissionsOfAsync(AdminRole role, RoleManager<AdminRole> roles, IAdminManifest manifest)
    {
        HashSet<string> declared = DeclaredPermissions(manifest);
        if (IsBuiltIn(role))
        {
            return (declared.Order(StringComparer.Ordinal).ToArray(), []);
        }

        string[] claimed = (await roles.GetClaimsAsync(role).ConfigureAwait(false))
            .Where(c => c.Type == AdminPermissions.ClaimType)
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return (claimed.Where(declared.Contains).ToArray(), claimed.Where(p => !declared.Contains(p)).ToArray());
    }

    internal static HashSet<string> DeclaredPermissions(IAdminManifest manifest) =>
        manifest.Permissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

    internal static bool IsDisabled(AdminUser user) => user.LockoutEnd == DateTimeOffset.MaxValue;

    internal static IResult RuleViolation(string detail) =>
        Results.Problem(detail: detail, statusCode: StatusCodes.Status400BadRequest, title: "The request breaks a rule");

    internal static IResult Failed(IdentityResult result) =>
        Results.Problem(detail: string.Join(' ', result.Errors.Select(e => e.Description)), statusCode: StatusCodes.Status400BadRequest);

    internal static IResult RoleNotFound() =>
        Results.Problem(detail: "The role does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");

    internal static IResult UserNotFound() =>
        Results.Problem(detail: "The user does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");

    internal static IResult ConflictResult() =>
        Results.Problem(detail: Conflict, statusCode: StatusCodes.Status409Conflict, title: "Conflict");

    [GeneratedRegex(@"^[\p{L}\p{N} _\-]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NamePattern();
}
