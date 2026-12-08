using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Identity;

/// <summary>Sign-in request.</summary>
public sealed record LoginRequest(string? Email, string? Password, bool RememberMe = false);

/// <summary>Body of <c>POST /api/admin/auth/login/two-factor</c>: exactly one of <paramref name="Code"/> and <paramref name="RecoveryCode"/>.</summary>
public sealed record TwoFactorLoginRequest(string? Code, string? RecoveryCode, bool RememberBrowser = false);

/// <summary>Body of <c>POST /api/admin/auth/passkey/request-options</c>.</summary>
public sealed record PasskeyRequestOptionsRequest(string? Email);

/// <summary>Body of <c>POST /api/admin/auth/passkey/login</c>. <paramref name="Credential"/> is the browser's <c>PublicKeyCredential.toJSON()</c>.</summary>
public sealed record PasskeyLoginRequest(JsonElement? Credential);

/// <summary>Answer of the password step when a second step follows. No session exists yet.</summary>
public sealed record TwoFactorRequiredResponse(bool TwoFactorRequired);

/// <summary>The signed-in user and what they may do.</summary>
/// <param name="Id">The user id.</param>
/// <param name="Email">The email.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="Permissions">The granted permissions.</param>
/// <param name="TwoFactorEnabled">Whether the user signs in with an authenticator app.</param>
/// <param name="TwoFactorSetupRequired">Whether the user is held back until they set up two-factor sign-in or a passkey.</param>
/// <param name="EmailConfirmed">Whether the user has confirmed their email address.</param>
public sealed record CurrentUserResponse(
    Guid Id,
    string Email,
    string DisplayName,
    IReadOnlyCollection<string> Permissions,
    bool TwoFactorEnabled = false,
    bool TwoFactorSetupRequired = false,
    bool EmailConfirmed = false);

/// <summary>
/// <c>/api/admin/auth</c>: login, logout and the current session.
/// </summary>
internal static class AuthEndpoints
{
    private const string InvalidCredentials = "Invalid email or password.";
    private const string Disabled = "This account is disabled.";
    private const string Locked = "This account is locked after too many failed attempts. Try again later.";
    internal const string ConfirmEmailFirst = "Confirm your email address first. We sent you a new link.";

    public static void Map(RouteGroupBuilder api)
    {
        RouteGroupBuilder auth = api.MapGroup("/auth");

        auth.MapPost("/login", LoginAsync).AllowAnonymous().Audited("auth.login");
        auth.MapPost("/login/two-factor", TwoFactorLoginAsync).AllowAnonymous().Audited("auth.login.two-factor");
        auth.MapPost("/passkey/request-options", PasskeyRequestOptionsAsync).AllowAnonymous().Audited("auth.login.passkey.options");
        auth.MapPost("/passkey/login", PasskeyLoginAsync).AllowAnonymous().Audited("auth.login.passkey");
        auth.MapPost("/logout", LogoutAsync).Audited("auth.logout");
        auth.MapGet("/me", MeAsync);
        AccountEmailEndpoints.MapAuth(auth);
    }

    internal static async Task<Results<Ok<CurrentUserResponse>, Ok<TwoFactorRequiredResponse>, ValidationProblem, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        UserManager<AdminUser> users,
        AdminSignInManager signIn,
        IAdminPermissionService permissions,
        IAdminAuditContext audit,
        TimeProvider time,
        IOptions<AdminOptions> options,
        IAdminAccountEmails emails,
        AdminSignInNotifier notifier)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            errors["email"] = ["Enter your email."];
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            errors["password"] = ["Enter your password."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // Nobody is signed in yet: the actor is the attempted email, and gets an id only on success. The password is never recorded.
        string attempted = request.Email!.Trim();
        audit.Actor(null, attempted);
        audit.Target("user", null, attempted);

        AdminUser? user = await users.FindByEmailAsync(request.Email!).ConfigureAwait(false);
        if (user is null)
        {
            return Unauthorized(InvalidCredentials);
        }

        SignInResult result = await signIn.CheckPasswordSignInAsync(user, request.Password!, lockoutOnFailure: true)
            .ConfigureAwait(false);

        if (result.IsLockedOut)
        {
            // A disabled account (locked out forever) is only reported to someone who knows the password,
            // so the message cannot be used to find out which emails exist or are disabled.
            if (IsDisabled(user))
            {
                return await users.CheckPasswordAsync(user, request.Password!).ConfigureAwait(false)
                    ? Unauthorized(Disabled)
                    : Unauthorized(InvalidCredentials);
            }

            return Unauthorized(Locked);
        }

        if (!result.Succeeded)
        {
            return Unauthorized(InvalidCredentials);
        }

        audit.Actor(user.Id, user.Email);
        audit.Target("user", user.Id.ToString(), user.Email);

        if (await RefuseUnconfirmedAsync(user, options.Value, emails).ConfigureAwait(false))
        {
            audit.Note("Email address not confirmed");
            return Unauthorized(ConfirmEmailFirst);
        }

        // Signs in (the sign-in time goes into the cookie; the absolute session lifetime counts from it),
        // or, with two-factor on and the browser not remembered, only stores the pending sign-in.
        SignInResult next = await signIn.SignInAfterPasswordAsync(user, request.RememberMe).ConfigureAwait(false);
        if (next.RequiresTwoFactor)
        {
            audit.Actor(null, attempted); // nobody is signed in until the second step
            audit.Note("Two-factor code required");
            return TypedResults.Ok(new TwoFactorRequiredResponse(true));
        }

        user.LastSignInAt = time.GetUtcNow();
        await users.UpdateAsync(user).ConfigureAwait(false);
        await notifier.OnSignedInAsync(user).ConfigureAwait(false);

        return TypedResults.Ok(await ToResponseAsync(user, permissions).ConfigureAwait(false));
    }

    /// <summary>The second step: an authenticator code or a recovery code, after a correct password.</summary>
    internal static async Task<Results<Ok<CurrentUserResponse>, ValidationProblem, ProblemHttpResult>> TwoFactorLoginAsync(
        TwoFactorLoginRequest request,
        UserManager<AdminUser> users,
        AdminSignInManager signIn,
        IAdminPermissionService permissions,
        IAdminAuditContext audit,
        TimeProvider time,
        AdminSignInNotifier notifier)
    {
        string? code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code;
        string? recoveryCode = string.IsNullOrWhiteSpace(request.RecoveryCode) ? null : request.RecoveryCode;
        if ((code is null) == (recoveryCode is null))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [recoveryCode is null ? "code" : "recoveryCode"] = [recoveryCode is null ? "Enter the code from your authenticator app." : "Enter either a code or a recovery code, not both."],
            });
        }

        AdminUser? user = await signIn.GetTwoFactorAuthenticationUserAsync().ConfigureAwait(false);
        if (user is null)
        {
            return Unauthorized("Sign in with your password first.");
        }

        audit.Actor(null, user.Email);
        audit.Target("user", user.Id.ToString(), user.Email);
        audit.Note(code is not null ? "Authenticator code" : "Recovery code"); // never the code itself

        if (await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return Unauthorized(IsDisabled(user) ? Disabled : Locked);
        }

        SignInResult result;
        if (code is not null)
        {
            // Wrong codes count towards the lockout, like wrong passwords do.
            result = await signIn.TwoFactorAuthenticatorSignInAsync(TwoFactorEndpoints.StripCode(code), isPersistent: false, rememberClient: request.RememberBrowser).ConfigureAwait(false);
        }
        else
        {
            result = await signIn.TwoFactorRecoveryCodeSignInAsync(recoveryCode!).ConfigureAwait(false);
            if (result.Succeeded && request.RememberBrowser)
            {
                await signIn.RememberTwoFactorClientAsync(user).ConfigureAwait(false);
            }
            else if (!result.Succeeded && !result.IsLockedOut)
            {
                await users.AccessFailedAsync(user).ConfigureAwait(false); // Identity does not count wrong recovery codes
            }
        }

        if (!result.Succeeded && !result.IsLockedOut && await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            result = SignInResult.LockedOut; // this failure was the one that locked the account
        }

        if (result.IsLockedOut)
        {
            return Unauthorized(IsDisabled(user) ? Disabled : Locked);
        }

        if (!result.Succeeded)
        {
            return Unauthorized("The code is not valid.");
        }

        audit.Actor(user.Id, user.Email);
        user.LastSignInAt = time.GetUtcNow();
        await users.UpdateAsync(user).ConfigureAwait(false);
        await notifier.OnSignedInAsync(user).ConfigureAwait(false);

        return TypedResults.Ok(await ToResponseAsync(user, permissions).ConfigureAwait(false));
    }

    /// <summary>Options for <c>navigator.credentials.get()</c>. Without an email (or for an unknown one) the options are not tied to a user, so the answer reveals nothing.</summary>
    internal static async Task<ContentHttpResult> PasskeyRequestOptionsAsync(
        PasskeyRequestOptionsRequest request,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn,
        IAdminAuditContext audit)
    {
        string? attempted = request.Email?.Trim();
        audit.Actor(null, string.IsNullOrEmpty(attempted) ? null : attempted);
        AdminUser? user = string.IsNullOrEmpty(attempted) ? null : await users.FindByEmailAsync(attempted).ConfigureAwait(false);

        string json = await signIn.MakePasskeyRequestOptionsAsync(user!).ConfigureAwait(false);
        return TypedResults.Content(json, "application/json");
    }

    /// <summary>Signs in with a passkey. A passkey with user verification is a full sign-in on its own.</summary>
    internal static async Task<Results<Ok<CurrentUserResponse>, ValidationProblem, ProblemHttpResult>> PasskeyLoginAsync(
        PasskeyLoginRequest request,
        UserManager<AdminUser> users,
        AdminSignInManager signIn,
        IAdminPermissionService permissions,
        IAdminAuditContext audit,
        TimeProvider time,
        IOptions<AdminOptions> options,
        IAdminAccountEmails emails,
        AdminSignInNotifier notifier)
    {
        string? credential = PasskeyEndpoints.CredentialText(request.Credential);
        if (credential is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["credential"] = ["The passkey is missing."] });
        }

        PasskeyAssertionResult<AdminUser> assertion;
        try
        {
            assertion = await signIn.PerformPasskeyAssertionAsync(credential).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException)
        {
            // No assertion is underway (request-options was not called, or its challenge expired), or the credential is not valid JSON.
            return Unauthorized(PasskeyEndpoints.NotVerified);
        }

        if (!assertion.Succeeded || assertion.User is null || assertion.Passkey is null)
        {
            return Unauthorized(PasskeyEndpoints.NotVerified);
        }

        AdminUser user = assertion.User;
        audit.Target("user", user.Id.ToString(), user.Email);
        audit.Actor(null, user.Email);

        if (await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            // Whoever holds the passkey is the user, so the specific message is fine here.
            return Unauthorized(IsDisabled(user) ? Disabled : Locked);
        }

        if (!await signIn.CanSignInAsync(user).ConfigureAwait(false))
        {
            return Unauthorized(PasskeyEndpoints.NotVerified);
        }

        if (await RefuseUnconfirmedAsync(user, options.Value, emails).ConfigureAwait(false))
        {
            audit.Note("Email address not confirmed");
            return Unauthorized(ConfirmEmailFirst);
        }

        // Stores the new signature counter.
        IdentityResult stored = await users.AddOrUpdatePasskeyAsync(user, assertion.Passkey).ConfigureAwait(false);
        if (!stored.Succeeded)
        {
            return Unauthorized(PasskeyEndpoints.NotVerified);
        }

        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [new Claim("amr", "passkey")]).ConfigureAwait(false);

        audit.Actor(user.Id, user.Email);
        user.LastSignInAt = time.GetUtcNow();
        await users.UpdateAsync(user).ConfigureAwait(false);
        await notifier.OnSignedInAsync(user).ConfigureAwait(false);

        return TypedResults.Ok(await ToResponseAsync(user, permissions).ConfigureAwait(false));
    }

    internal static async Task<NoContent> LogoutAsync(SignInManager<AdminUser> signIn, ClaimsPrincipal principal, AdminSessionStore sessions)
    {
        if (AdminSessionStore.GetSessionId(principal) is { } sessionId)
        {
            await sessions.RevokeAsync(sessionId, AdminSessionStore.SignedOut).ConfigureAwait(false);
        }

        await signIn.SignOutAsync().ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<CurrentUserResponse>, UnauthorizedHttpResult>> MeAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        return user is null
            ? TypedResults.Unauthorized()
            : TypedResults.Ok(await ToResponseAsync(user, permissions).ConfigureAwait(false));
    }

    internal static async Task<CurrentUserResponse> ToResponseAsync(AdminUser user, IAdminPermissionService permissions)
    {
        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(user).ConfigureAwait(false);
        return new CurrentUserResponse(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName ?? user.Email ?? string.Empty,
            granted.Order(StringComparer.Ordinal).ToList(),
            user.TwoFactorEnabled,
            await permissions.IsTwoFactorSetupRequiredAsync(user).ConfigureAwait(false),
            user.EmailConfirmed);
    }

    /// <summary>With <c>Admin:Security:RequireConfirmedEmail</c> on, an unconfirmed user is refused and gets a new verification email (within the per-user limit).</summary>
    private static async Task<bool> RefuseUnconfirmedAsync(AdminUser user, AdminOptions options, IAdminAccountEmails emails)
    {
        if (!options.Security.RequireConfirmedEmail || user.EmailConfirmed)
        {
            return false;
        }

        if (emails.TryAcquireVerification(user))
        {
            await emails.SendVerificationAsync(user).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>A disabled account is locked out forever.</summary>
    private static bool IsDisabled(AdminUser user) => user.LockoutEnd == DateTimeOffset.MaxValue;

    private static ProblemHttpResult Unauthorized(string detail) =>
        TypedResults.Problem(detail: detail, statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in failed");
}
