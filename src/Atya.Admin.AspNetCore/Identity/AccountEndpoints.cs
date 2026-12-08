using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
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
    internal const string SessionNotFound = "Session not found.";
    internal const string CurrentSession = "Use Sign out to end the session you are using.";

    public static void Map(RouteGroupBuilder api)
    {
        RouteGroupBuilder account = api.MapGroup("/account");

        account.MapPut("/profile", UpdateProfileAsync).Audited("account.profile");
        account.MapPost("/change-password", ChangePasswordAsync).Audited("account.change-password");
        account.MapPost("/sign-out-others", SignOutOthersAsync).Audited("account.sign-out-others");
        account.MapGet("/sessions", ListSessionsAsync);
        account.MapDelete("/sessions/{id:guid}", RevokeSessionAsync).Audited("account.sessions.revoke");
        AccountEmailEndpoints.MapAccount(account);
        TwoFactorEndpoints.Map(account);
        PasskeyEndpoints.Map(account);
    }

    internal static async Task<Results<Ok<CurrentUserResponse>, ValidationProblem, UnauthorizedHttpResult>> UpdateProfileAsync(
        UpdateProfileRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        string displayName = request.DisplayName?.Trim() ?? string.Empty;
        if (displayName.Length == 0)
        {
            return Invalid("displayName", "Enter your display name.");
        }

        if (displayName.Length > MaxDisplayNameLength)
        {
            return Invalid("displayName", $"Display name must be at most {MaxDisplayNameLength} characters.");
        }

        string? previousName = user.DisplayName;
        user.DisplayName = displayName;
        IdentityResult updated = await users.UpdateAsync(user).ConfigureAwait(false);
        if (updated.Succeeded && !string.Equals(previousName, displayName, StringComparison.Ordinal))
        {
            audit.Change("displayName", previousName, displayName);
        }

        return updated.Succeeded
            ? TypedResults.Ok(await AuthEndpoints.ToResponseAsync(user, permissions).ConfigureAwait(false))
            : TypedResults.ValidationProblem(ToErrors(updated.Errors, "displayName"));
    }

    internal static async Task<Results<NoContent, ValidationProblem, UnauthorizedHttpResult>> ChangePasswordAsync(
        ChangePasswordRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn,
        IAdminAccountEmails emails,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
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

        audit.Note("Password changed by the user"); // never the passwords themselves
        await AdminSession.RefreshAsync(signIn, user, principal).ConfigureAwait(false); // keep this session
        await emails.SendPasswordChangedAlertAsync(user).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, UnauthorizedHttpResult>> SignOutOthersAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        AdminSessionStore sessions,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        audit.Note("Signed out all other sessions");

        // Only the records change: the security stamp stays, so the current session needs no refresh.
        await sessions.RevokeOthersAsync(user.Id, AdminSessionStore.GetSessionId(principal), AdminSessionStore.RevokedOthers).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<IReadOnlyList<AdminSessionResponse>>, UnauthorizedHttpResult>> ListSessionsAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        AdminSessionStore sessions)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(await sessions.ListActiveAsync(user.Id, AdminSessionStore.GetSessionId(principal)).ConfigureAwait(false));
    }

    internal static async Task<Results<NoContent, ProblemHttpResult, UnauthorizedHttpResult>> RevokeSessionAsync(
        Guid id,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        AdminSessionStore sessions,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (AdminSessionStore.GetSessionId(principal) == id)
        {
            return TypedResults.Problem(detail: CurrentSession, statusCode: StatusCodes.Status400BadRequest, title: "The request breaks a rule");
        }

        AdminSessionRecord? session = await sessions.FindActiveAsync(user.Id, id).ConfigureAwait(false);
        if (session is null)
        {
            return TypedResults.Problem(detail: SessionNotFound, statusCode: StatusCodes.Status404NotFound, title: "Not found");
        }

        await sessions.RevokeAsync(id, AdminSessionStore.Revoked).ConfigureAwait(false);
        audit.Note(AdminSessionStore.FormatNote(session));
        return TypedResults.NoContent();
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });

    private static Dictionary<string, string[]> ToErrors(IEnumerable<IdentityError> identityErrors, string field) =>
        new(StringComparer.Ordinal) { [field] = identityErrors.Select(e => e.Description).ToArray() };
}
