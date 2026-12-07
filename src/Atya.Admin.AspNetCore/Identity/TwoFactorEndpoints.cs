using System.Globalization;
using System.Security.Claims;
using System.Text;
using Atya.Admin.Audit;
using Atya.Admin.Email;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Identity;

/// <summary>Body of <c>POST /api/admin/account/two-factor/enable</c>.</summary>
public sealed record EnableTwoFactorRequest(string? Code);

/// <summary>Body of <c>POST /api/admin/account/two-factor/disable</c> and <c>/recovery-codes</c>.</summary>
public sealed record TwoFactorPasswordRequest(string? CurrentPassword);

/// <summary>Result of <c>GET /api/admin/account/two-factor</c>.</summary>
public sealed record TwoFactorStatusResponse(bool Enabled, int RecoveryCodesLeft, bool BrowserRemembered);

/// <summary>Result of <c>POST /api/admin/account/two-factor/setup</c>.</summary>
public sealed record TwoFactorSetupResponse(string SharedKey, string AuthenticatorUri);

/// <summary>Result of enabling two-factor sign-in or asking for new recovery codes. Shown once.</summary>
public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);

/// <summary>
/// <c>/api/admin/account/two-factor</c>: authenticator-app sign-in for the signed-in user.
/// Codes and keys are never audited.
/// </summary>
internal static class TwoFactorEndpoints
{
    internal const string Issuer = "Atya Admin";
    internal const int RecoveryCodeCount = 10;
    internal const string InvalidCode = "The code is not valid.";
    internal const string WrongPassword = "The current password is incorrect.";
    internal const string AlreadyOn = "Two-factor sign-in is already on.";
    internal const string NotOn = "Two-factor sign-in is not on.";

    public static void Map(RouteGroupBuilder account)
    {
        RouteGroupBuilder group = account.MapGroup("/two-factor");

        group.MapGet("/", StatusAsync);
        group.MapPost("/setup", SetupAsync).Audited("account.two-factor.setup");
        group.MapPost("/enable", EnableAsync).Audited("account.two-factor.enable");
        group.MapPost("/disable", DisableAsync).Audited("account.two-factor.disable");
        group.MapPost("/recovery-codes", NewRecoveryCodesAsync).Audited("account.two-factor.recovery-codes");
        group.MapPost("/forget-browser", ForgetBrowserAsync).Audited("account.two-factor.forget-browser");
    }

    internal static async Task<Results<Ok<TwoFactorStatusResponse>, UnauthorizedHttpResult>> StatusAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        bool enabled = await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false);
        int left = enabled ? await users.CountRecoveryCodesAsync(user).ConfigureAwait(false) : 0;
        bool remembered = enabled && await signIn.IsTwoFactorClientRememberedAsync(user).ConfigureAwait(false);
        return TypedResults.Ok(new TwoFactorStatusResponse(enabled, left, remembered));
    }

    /// <summary>Creates a new shared key. Only while two-factor is off: a key that is in use is never replaced or shown again.</summary>
    internal static async Task<Results<Ok<TwoFactorSetupResponse>, ProblemHttpResult, UnauthorizedHttpResult>> SetupAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            return Rule(AlreadyOn);
        }

        // Updates the security stamp; the caller's own session is refreshed below.
        IdentityResult reset = await users.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
        string? key = reset.Succeeded ? await users.GetAuthenticatorKeyAsync(user).ConfigureAwait(false) : null;
        if (string.IsNullOrEmpty(key))
        {
            return TypedResults.Problem(detail: "The key could not be created.", statusCode: StatusCodes.Status400BadRequest);
        }

        await AdminSession.RefreshAsync(signIn, user, principal).ConfigureAwait(false);
        audit.Note("Created an authenticator key"); // never the key itself
        return TypedResults.Ok(new TwoFactorSetupResponse(FormatKey(key), AuthenticatorUri(user.Email ?? string.Empty, key)));
    }

    internal static async Task<Results<Ok<RecoveryCodesResponse>, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> EnableAsync(
        EnableTwoFactorRequest request,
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
        string code = StripCode(request.Code);
        if (code.Length == 0)
        {
            return Invalid("code", "Enter the code from your authenticator app.");
        }

        if (await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            return Rule(AlreadyOn);
        }

        bool valid = !string.IsNullOrEmpty(await users.GetAuthenticatorKeyAsync(user).ConfigureAwait(false))
            && await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code).ConfigureAwait(false);
        if (!valid)
        {
            return Invalid("code", InvalidCode);
        }

        // Both update the security stamp, which ends every other session.
        IdentityResult enabled = await users.SetTwoFactorEnabledAsync(user, true).ConfigureAwait(false);
        IEnumerable<string>? codes = enabled.Succeeded
            ? await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount).ConfigureAwait(false)
            : null;
        if (codes is null)
        {
            return TypedResults.Problem(detail: "Two-factor sign-in could not be turned on.", statusCode: StatusCodes.Status400BadRequest);
        }

        await AdminSession.RefreshAsync(signIn, user, principal).ConfigureAwait(false);
        audit.Change("twoFactorEnabled", false, true);
        audit.Note("Two-factor sign-in turned on");
        await emails.SendTwoFactorChangedAlertAsync(user, enabled: true).ConfigureAwait(false);
        return TypedResults.Ok(new RecoveryCodesResponse(codes.ToList()));
    }

    internal static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> DisableAsync(
        TwoFactorPasswordRequest request,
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
        if (string.IsNullOrEmpty(request.CurrentPassword))
        {
            return Invalid("currentPassword", "Enter your current password.");
        }

        if (!await users.CheckPasswordAsync(user, request.CurrentPassword).ConfigureAwait(false))
        {
            return Invalid("currentPassword", WrongPassword);
        }

        if (!await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            return Rule(NotOn);
        }

        // Both update the security stamp, which ends every other session. A new key means the old app entry is useless.
        IdentityResult result = await users.SetTwoFactorEnabledAsync(user, false).ConfigureAwait(false);
        if (result.Succeeded)
        {
            result = await users.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
        }

        if (!result.Succeeded)
        {
            return TypedResults.Problem(detail: "Two-factor sign-in could not be turned off.", statusCode: StatusCodes.Status400BadRequest);
        }

        await signIn.ForgetTwoFactorClientAsync().ConfigureAwait(false);
        await AdminSession.RefreshAsync(signIn, user, principal).ConfigureAwait(false);
        audit.Change("twoFactorEnabled", true, false);
        audit.Note("Two-factor sign-in turned off");
        await emails.SendTwoFactorChangedAlertAsync(user, enabled: false).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<RecoveryCodesResponse>, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> NewRecoveryCodesAsync(
        TwoFactorPasswordRequest request,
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
        if (string.IsNullOrEmpty(request.CurrentPassword))
        {
            return Invalid("currentPassword", "Enter your current password.");
        }

        if (!await users.CheckPasswordAsync(user, request.CurrentPassword).ConfigureAwait(false))
        {
            return Invalid("currentPassword", WrongPassword);
        }

        if (!await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            return Rule(NotOn);
        }

        IEnumerable<string>? codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount).ConfigureAwait(false);
        IdentityResult stamp = await users.UpdateSecurityStampAsync(user).ConfigureAwait(false); // ends every other session
        if (codes is null || !stamp.Succeeded)
        {
            return TypedResults.Problem(detail: "New recovery codes could not be created.", statusCode: StatusCodes.Status400BadRequest);
        }

        await AdminSession.RefreshAsync(signIn, user, principal).ConfigureAwait(false);
        audit.Note("Created new recovery codes"); // never the codes themselves
        await emails.SendRecoveryCodesAlertAsync(user).ConfigureAwait(false);
        return TypedResults.Ok(new RecoveryCodesResponse(codes.ToList()));
    }

    internal static async Task<Results<NoContent, UnauthorizedHttpResult>> ForgetBrowserAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        audit.Note("Forgot this browser for two-factor sign-in");
        await signIn.ForgetTwoFactorClientAsync().ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    /// <summary>Groups the key in blocks of four, lowercase, for typing into an app by hand.</summary>
    internal static string FormatKey(string key)
    {
        var result = new StringBuilder(key.Length + (key.Length / 4) + 1);
        int position = 0;
        while (position + 4 < key.Length)
        {
            result.Append(key.AsSpan(position, 4)).Append(' ');
            position += 4;
        }

        if (position < key.Length)
        {
            result.Append(key.AsSpan(position));
        }

        return result.ToString().ToLowerInvariant();
    }

    internal static string AuthenticatorUri(string email, string key) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{Uri.EscapeDataString(email)}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6");

    /// <summary>Removes the spaces and hyphens people type or copy into a code.</summary>
    internal static string StripCode(string? code) =>
        (code ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });

    private static ProblemHttpResult Rule(string detail) =>
        TypedResults.Problem(detail: detail, statusCode: StatusCodes.Status400BadRequest, title: "The request breaks a rule");
}
