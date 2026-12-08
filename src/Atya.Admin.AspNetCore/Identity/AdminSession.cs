using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Identity;

/// <summary>
/// The sign-in time stored in the session cookie, used to enforce the absolute session lifetime.
/// </summary>
internal static class AdminSession
{
    /// <summary>The claim holding the sign-in time (Unix seconds).</summary>
    public const string SignedInAtClaim = "atya.signed-in-at";

    /// <summary>The claim holding the id of the session record (table <c>identity.sessions</c>).</summary>
    public const string SessionIdClaim = "atya.session-id";

    public static Claim CreateSignedInAt(TimeProvider time) =>
        new(SignedInAtClaim, time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64);

    public static bool TryGetSignedInAt(ClaimsPrincipal? principal, out DateTimeOffset signedInAt)
    {
        signedInAt = default;
        string? value = principal?.FindFirstValue(SignedInAtClaim);
        if (!long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long seconds))
        {
            return false;
        }

        signedInAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return true;
    }

    /// <summary>Signs the user in again (new claims, same cookie properties) keeping the original sign-in time.</summary>
    public static async Task RefreshAsync(SignInManager<AdminUser> signIn, AdminUser user, ClaimsPrincipal current)
    {
        AuthenticateResult auth = await signIn.Context.AuthenticateAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        await signIn.SignInWithClaimsAsync(user, auth.Properties, KeptClaims(current)).ConfigureAwait(false);
    }

    /// <summary>The claims that survive a refresh of the principal.</summary>
    public static IEnumerable<Claim> KeptClaims(ClaimsPrincipal? principal) =>
        principal?.Claims.Where(c => c.Type is SignedInAtClaim or SessionIdClaim or ClaimTypes.AuthenticationMethod).ToList() ?? [];
}
