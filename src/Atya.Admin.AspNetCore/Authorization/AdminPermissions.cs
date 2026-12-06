using Atya.Admin.Modules;

namespace Atya.Admin.Authorization;

/// <summary>
/// Built-in permission names, role names and claim types.
/// </summary>
public static class AdminPermissions
{
    /// <summary>Required for everything in the admin except signing in and out.</summary>
    public const string AdminAccess = "admin.access";

    /// <summary>The role that implicitly holds every permission, including ones added later.</summary>
    public const string SuperAdminRole = "super-admin";

    /// <summary>Claim type of a permission granted to a role.</summary>
    public const string ClaimType = "atya.permission";

    /// <summary>Prefix of the authorization policy generated for a permission.</summary>
    public const string PolicyPrefix = "Permission:";

    /// <summary>The platform's own permissions (module id <c>admin</c> is reserved for the platform).</summary>
    internal static readonly PermissionDefinition[] Platform =
    [
        new(AdminAccess, "Open the admin"),
    ];
}
