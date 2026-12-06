using System.Security.Claims;
using Atya.Admin.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Identity;

/// <summary>Body of <c>PUT /api/admin/account/profile</c>.</summary>
public sealed record UpdateProfileRequest(string? DisplayName);

/// <summary>Body of <c>POST /api/admin/account/change-password</c>.</summary>
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <summary>
/// <c>/api/admin/account</c>: self-service for the signed-in user. Needs a session, not <c>admin.access</c>.
/// </summary>
internal static class AccountEndpoints
{
    internal const int MaxDisplayNameLength = 100;

    public static void Map(RouteGroupBuilder api)
    {
        RouteGroupBuilder account = api.MapGroup("/account");

        account.MapPut("/profile", UpdateProfileAsync);
        account.MapPost("/change-password", ChangePasswordAsync);
        account.MapPost("/sign-out-others", SignOutOthersAsync);
    }

    internal static async Task<Results<Ok<CurrentUserResponse>, ValidationProblem, UnauthorizedHttpResult>> UpdateProfileAsync(
        UpdateProfileRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        string displayName = request.DisplayName?.Trim() ?? string.Empty;
        if (displayName.Length == 0)
        {
            return Invalid("displayName", "Enter your display name.");
        }

        if (displayName.Length > MaxDisplayNameLength)
        {
            return Invalid("displayName", $"Display name must be at most {MaxDisplayNameLength} characters.");
        }

        user.DisplayName = displayName;
        IdentityResult updated = await users.UpdateAsync(user).ConfigureAwait(false);
        return updated.Succeeded
            ? TypedResults.Ok(AuthEndpoints.ToResponse(user, await permissions.GetGrantedAsync(user).ConfigureAwait(false)))
            : TypedResults.ValidationProblem(ToErrors(updated.Errors, "displayName"));
    }

    internal static async Task<Results<NoContent, ValidationProblem, UnauthorizedHttpResult>> ChangePasswordAsync(
        ChangePasswordRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(request.CurrentPassword))
        {
            errors["currentPassword"] = ["Enter your current password."];
        }

        if (string.IsNullOrEmpty(request.NewPassword))
        {
            errors["newPassword"] = ["Enter a new password."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // Also updates the security stamp, which ends every other session.
        IdentityResult result = await users.ChangePasswordAsync(user, request.CurrentPassword!, request.NewPassword!).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == "PasswordMismatch"))
            {
                return Invalid("currentPassword", "The current password is incorrect.");
            }

            return TypedResults.ValidationProblem(ToErrors(result.Errors, "newPassword"));
        }

        await signIn.RefreshSignInAsync(user).ConfigureAwait(false); // keep this session
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, UnauthorizedHttpResult>> SignOutOthersAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        await signIn.RefreshSignInAsync(user).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });

    private static Dictionary<string, string[]> ToErrors(IEnumerable<IdentityError> identityErrors, string field) =>
        new(StringComparer.Ordinal) { [field] = identityErrors.Select(e => e.Description).ToArray() };
}
