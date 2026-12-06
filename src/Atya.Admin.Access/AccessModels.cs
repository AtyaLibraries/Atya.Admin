namespace Atya.Admin.Access;

/// <summary>A role as returned by the Access API.</summary>
/// <param name="Id">Role id.</param>
/// <param name="Name">Role name.</param>
/// <param name="IsBuiltIn">True for <c>super-admin</c>.</param>
/// <param name="Description">What the role is for, or <see langword="null"/>; fixed for <c>super-admin</c>.</param>
/// <param name="Permissions">Declared permissions granted by the role, sorted; every declared permission for <c>super-admin</c>.</param>
/// <param name="UnknownPermissions">Stale permission claims that no module declares any more, sorted.</param>
/// <param name="UserCount">Number of users holding the role.</param>
/// <param name="ConcurrencyStamp">Send back on update to detect concurrent edits.</param>
public sealed record RoleResponse(
    Guid Id,
    string Name,
    bool IsBuiltIn,
    string? Description,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> UnknownPermissions,
    int UserCount,
    string ConcurrencyStamp);

/// <summary>A role reference, as returned for a user's roles.</summary>
/// <param name="Id">Role id.</param>
/// <param name="Name">Role name.</param>
/// <param name="IsBuiltIn">True for <c>super-admin</c>.</param>
public sealed record RoleRef(Guid Id, string Name, bool IsBuiltIn);

/// <summary>Body of <c>POST /api/admin/access/roles</c>.</summary>
public sealed record CreateRoleRequest(string? Name, string[]? Permissions, string? Description = null);

/// <summary>Body of <c>PUT /api/admin/access/roles/{id}</c>; replaces the whole permission set.</summary>
public sealed record UpdateRoleRequest(string? Name, string[]? Permissions, string? ConcurrencyStamp, string? Description = null);

/// <summary>Body of <c>PUT /api/admin/access/users/{userId}/roles</c>; replaces the user's roles.</summary>
public sealed record SetUserRolesRequest(Guid[]? RoleIds);

/// <summary>Body of <c>POST /api/admin/access/roles/{id}/duplicate</c>.</summary>
public sealed record DuplicateRoleRequest(string? Name);

/// <summary>A permission a user holds, with the roles that grant it.</summary>
/// <param name="Name">Permission name.</param>
/// <param name="DisplayName">Text shown when granting it.</param>
/// <param name="IsDangerous">Marked dangerous by its module.</param>
/// <param name="Sources">Names of the roles that grant it, sorted.</param>
public sealed record EffectivePermissionResponse(string Name, string DisplayName, bool IsDangerous, IReadOnlyList<string> Sources);
