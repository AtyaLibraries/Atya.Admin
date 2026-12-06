using Atya.Admin.Identity;

namespace Atya.Admin.Users;

/// <summary>A user as returned by the Users API.</summary>
/// <param name="Id">User id.</param>
/// <param name="Email">Email address.</param>
/// <param name="DisplayName">Name shown in the admin UI.</param>
/// <param name="CreatedAt">When the user was created.</param>
/// <param name="IsDisabled">Disabled by an admin.</param>
/// <param name="IsLockedOut">Temporarily locked after failed sign-ins (not disabled).</param>
/// <param name="LastSignInAt">When the user last signed in, or <see langword="null"/> if never.</param>
/// <param name="Roles">Role names, sorted.</param>
public sealed record UserResponse(
    Guid Id,
    string Email,
    string DisplayName,
    DateTimeOffset CreatedAt,
    bool IsDisabled,
    bool IsLockedOut,
    DateTimeOffset? LastSignInAt,
    IReadOnlyList<string> Roles);

/// <summary>One page of users.</summary>
/// <param name="Items">The users on this page.</param>
/// <param name="PageNumber">One-based page number.</param>
/// <param name="PageSize">Page size.</param>
/// <param name="TotalCount">Total users matching the search.</param>
/// <param name="TotalPages">Total pages.</param>
public sealed record UserPageResponse(
    IReadOnlyList<UserResponse> Items,
    int PageNumber,
    int PageSize,
    int TotalCount,
    int TotalPages);

/// <summary>Body of <c>POST /api/admin/users</c>.</summary>
public sealed record CreateUserRequest(string? Email, string? DisplayName, string? Password);

/// <summary>Body of <c>PUT /api/admin/users/{id}</c>.</summary>
public sealed record UpdateUserRequest(string? Email, string? DisplayName);

/// <summary>Body of <c>POST /api/admin/users/{id}/reset-password</c>.</summary>
public sealed record ResetPasswordRequest(string? NewPassword);

/// <summary>Query of <c>GET /api/admin/users</c>.</summary>
internal sealed record ListUsersQuery(int Page, int PageSize, string? Search, string? Sort, string? Dir, string? Role = null);

/// <summary>Email and display name to validate; <paramref name="ExistingId"/> is the user being edited, if any.</summary>
internal sealed record UserInput(Guid? ExistingId, string? Email, string? DisplayName);

internal static class UserMapping
{
    public static bool IsDisabled(AdminUser user) => user.LockoutEnd == DateTimeOffset.MaxValue;

    public static UserResponse ToResponse(AdminUser user, IReadOnlyList<string> roles, DateTimeOffset now) =>
        new(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName ?? user.Email ?? string.Empty,
            user.CreatedAt,
            IsDisabled(user),
            !IsDisabled(user) && user.LockoutEnd is { } end && end > now,
            user.LastSignInAt,
            roles);
}
