using System.Globalization;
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

/// <summary>Body of <c>POST /api/admin/auth/invitation/check</c>.</summary>
public sealed record InvitationCheckRequest(string? UserId, string? Token);

/// <summary>Answer of <c>POST /api/admin/auth/invitation/check</c>.</summary>
public sealed record InvitationInfoResponse(string Email, string DisplayName);

/// <summary>Body of <c>POST /api/admin/auth/invitation/accept</c>.</summary>
public sealed record AcceptInvitationRequest(string? UserId, string? Token, string? Password);

/// <summary>Body of <c>POST /api/admin/auth/password/forgot</c>.</summary>
public sealed record ForgotPasswordRequest(string? Email);

/// <summary>Body of <c>POST /api/admin/auth/password/reset</c>.</summary>
public sealed record ResetPasswordWithTokenRequest(string? UserId, string? Token, string? NewPassword);

/// <summary>Body of <c>POST /api/admin/auth/email/confirm</c>.</summary>
public sealed record ConfirmEmailRequest(string? UserId, string? Token);

/// <summary>
/// The anonymous account email flows under <c>/api/admin/auth</c> (accept an invitation, forgot and reset password, confirm an email address)
/// and sending a verification email for the signed-in user. Tokens are only read from the request; they are never logged, audited or returned.
/// </summary>
internal static class AccountEmailEndpoints
{
    internal const string InvalidInvitation = "This invitation link is invalid or has expired.";
    internal const string InvalidLink = "This link is invalid or has expired.";
    internal const string AlreadyConfirmed = "Your email is already confirmed.";
    internal const string TooManyVerifications = "Too many verification emails. Try again in a few minutes.";

    public static void MapAuth(RouteGroupBuilder auth)
    {
        auth.MapPost("/invitation/check", InvitationCheckAsync).AllowAnonymous().Audited("auth.invitation.check");
        auth.MapPost("/invitation/accept", InvitationAcceptAsync).AllowAnonymous().Audited("auth.invitation.accept");
        auth.MapPost("/password/forgot", ForgotPasswordAsync).AllowAnonymous().Audited("auth.password.forgot");
        auth.MapPost("/password/reset", ResetPasswordAsync).AllowAnonymous().Audited("auth.password.reset");
        auth.MapPost("/email/confirm", ConfirmEmailAsync).AllowAnonymous().Audited("auth.email.confirm");
    }

    public static void MapAccount(RouteGroupBuilder account) =>
        account.MapPost("/email/send-verification", SendVerificationAsync).Audited("account.email.send-verification");

    internal static async Task<Results<Ok<InvitationInfoResponse>, ProblemHttpResult>> InvitationCheckAsync(
        InvitationCheckRequest request,
        UserManager<AdminUser> users,
        IAdminAuditContext audit)
    {
        AdminUser? user = await FindInvitedAsync(users, request.UserId, request.Token).ConfigureAwait(false);
        if (user is null)
        {
            return Invalid(InvalidInvitation);
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        return TypedResults.Ok(new InvitationInfoResponse(user.Email ?? string.Empty, user.DisplayName ?? user.Email ?? string.Empty));
    }

    internal static async Task<Results<Ok<CurrentUserResponse>, ValidationProblem, ProblemHttpResult>> InvitationAcceptAsync(
        AcceptInvitationRequest request,
        UserManager<AdminUser> users,
        AdminSignInManager signIn,
        AdminSignInNotifier notifier,
        IAdminPermissionService permissions,
        IAdminAuditContext audit,
        TimeProvider time)
    {
        AdminUser? user = await FindInvitedAsync(users, request.UserId, request.Token).ConfigureAwait(false);
        if (user is null)
        {
            return Invalid(InvalidInvitation);
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (string.IsNullOrEmpty(request.Password))
        {
            return Field("password", ["Enter a password."]);
        }

        // Sets the password (the password rules apply) and updates the security stamp, so the link works once.
        IdentityResult added = await users.AddPasswordAsync(user, request.Password).ConfigureAwait(false);
        if (!added.Succeeded)
        {
            return Field("password", added.Errors.Select(e => e.Description).ToArray());
        }

        user.EmailConfirmed = true;
        user.InvitedAt = null;
        user.LastSignInAt = time.GetUtcNow();
        IdentityResult updated = await users.UpdateAsync(user).ConfigureAwait(false);
        if (!updated.Succeeded)
        {
            return TypedResults.Problem(detail: "The invitation could not be accepted.", statusCode: StatusCodes.Status400BadRequest);
        }

        audit.Actor(user.Id, user.Email);
        audit.Note("Invitation accepted");
        await signIn.SignInAsync(user, isPersistent: false).ConfigureAwait(false);
        await notifier.OnSignedInAsync(user).ConfigureAwait(false);
        return TypedResults.Ok(await AuthEndpoints.ToResponseAsync(user, permissions).ConfigureAwait(false));
    }

    /// <summary>Always 202 with no body, whether the email belongs to a user or not, so the answer reveals nothing.</summary>
    internal static async Task<Results<Accepted, ValidationProblem>> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        UserManager<AdminUser> users,
        IAdminAccountEmails emails,
        IAdminAuditContext audit)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return Field("email", ["Enter your email."]);
        }

        string attempted = request.Email.Trim();
        audit.Actor(null, attempted);

        AdminUser? user = await users.FindByEmailAsync(attempted).ConfigureAwait(false);
        if (user is not null)
        {
            audit.Target("user", user.Id.ToString(), user.Email);
            if (!IsDisabled(user) && user.PasswordHash is not null)
            {
                await emails.SendPasswordResetAsync(user).ConfigureAwait(false);
            }
        }

        return TypedResults.Accepted((string?)null);
    }

    internal static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ResetPasswordAsync(
        ResetPasswordWithTokenRequest request,
        UserManager<AdminUser> users,
        IAdminAccountEmails emails,
        IAdminAuditContext audit)
    {
        AdminUser? user = await FindAsync(users, request.UserId).ConfigureAwait(false);
        if (user is null || IsDisabled(user) || user.PasswordHash is null || string.IsNullOrEmpty(request.Token))
        {
            return Invalid(InvalidLink);
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (string.IsNullOrEmpty(request.NewPassword))
        {
            return Field("newPassword", ["Enter a new password."]);
        }

        // Checks the token first, then the password rules; updates the security stamp, which ends every session and uses the link up.
        IdentityResult result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))
                ? Invalid(InvalidLink)
                : Field("newPassword", result.Errors.Select(e => e.Description).ToArray());
        }

        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await users.SetLockoutEndDateAsync(user, null).ConfigureAwait(false);
        audit.Actor(user.Id, user.Email);
        audit.Note("Password reset with an emailed link"); // never the password or the token
        await emails.SendPasswordChangedAlertAsync(user).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, ProblemHttpResult>> ConfirmEmailAsync(
        ConfirmEmailRequest request,
        UserManager<AdminUser> users,
        IAdminAuditContext audit)
    {
        AdminUser? user = await FindAsync(users, request.UserId).ConfigureAwait(false);
        if (user is null
            || user.EmailConfirmed
            || string.IsNullOrEmpty(request.Token)
            || !await users.VerifyUserTokenAsync(user, EmailConfirmationTokenProvider.ProviderName, AdminTokenPurposes.EmailConfirmation(user), request.Token).ConfigureAwait(false))
        {
            return Invalid(InvalidLink);
        }

        user.EmailConfirmed = true;
        IdentityResult updated = await users.UpdateAsync(user).ConfigureAwait(false);
        if (!updated.Succeeded)
        {
            return Invalid(InvalidLink);
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        audit.Actor(user.Id, user.Email);
        audit.Change("emailConfirmed", false, true);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, ProblemHttpResult, UnauthorizedHttpResult>> SendVerificationAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminAccountEmails emails,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (user.EmailConfirmed)
        {
            return TypedResults.Problem(detail: AlreadyConfirmed, statusCode: StatusCodes.Status400BadRequest, title: "The request breaks a rule");
        }

        if (!emails.TryAcquireVerification(user))
        {
            return TypedResults.Problem(detail: TooManyVerifications, statusCode: StatusCodes.Status429TooManyRequests, title: "Too many requests");
        }

        await emails.SendVerificationAsync(user).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    /// <summary>The user of an invitation link: invited, not yet accepted, not disabled, and the token is valid. Otherwise <see langword="null"/>.</summary>
    private static async Task<AdminUser?> FindInvitedAsync(UserManager<AdminUser> users, string? userId, string? token)
    {
        AdminUser? user = await FindAsync(users, userId).ConfigureAwait(false);
        if (user is null
            || user.InvitedAt is null
            || user.PasswordHash is not null
            || IsDisabled(user)
            || string.IsNullOrEmpty(token)
            || !await users.VerifyUserTokenAsync(user, InvitationTokenProvider.ProviderName, AdminTokenPurposes.Invitation, token).ConfigureAwait(false))
        {
            return null;
        }

        return user;
    }

    private static async Task<AdminUser?> FindAsync(UserManager<AdminUser> users, string? userId) =>
        Guid.TryParse(userId, CultureInfo.InvariantCulture, out Guid id)
            ? await users.FindByIdAsync(id.ToString()).ConfigureAwait(false)
            : null;

    private static bool IsDisabled(AdminUser user) => user.LockoutEnd == DateTimeOffset.MaxValue;

    private static ProblemHttpResult Invalid(string detail) =>
        TypedResults.Problem(detail: detail, statusCode: StatusCodes.Status400BadRequest, title: "The link is not valid");

    private static ValidationProblem Field(string field, string[] messages) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = messages });
}
