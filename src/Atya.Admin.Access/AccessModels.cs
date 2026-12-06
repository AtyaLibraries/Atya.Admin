namespace Atya.Admin.Access;

/// <summary>A role as returned by the Access API.</summary>
/// <param name="Id">Role id.</param>
/// <param name="Name">Role name.</param>
/// <param name="IsBuiltIn">True for <c>super-admin</c>.</param>
/// <param name="Permissions">Declared permissions granted by the role, sorted; every declared permission for <c>super-admin</c>.</param>
/// <param name="UnknownPermissions">Stale permission claims that no module declares any more, sorted.</param>
/// <param name="UserCount">Number of users holding the role.</param>
/// <param name="ConcurrencyStamp">Send back on update to detect concurrent edits.</param>
public sealed record RoleResponse(
    Guid Id,
    string Name,
    bool IsBuiltIn,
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
public sealed record CreateRoleRequest(string? Name, string[]? Permissions);

/// <summary>Body of <c>PUT /api/admin/access/roles/{id}</c>; replaces the whole permission set.</summary>
public sealed record UpdateRoleRequest(string? Name, string[]? Permissions, string? ConcurrencyStamp);

/// <summary>Body of <c>PUT /api/admin/access/users/{userId}/roles</c>; replaces the user's roles.</summary>
public sealed record SetUserRolesRequest(Guid[]? RoleIds);
