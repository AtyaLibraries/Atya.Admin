using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Identity;

/// <summary>
/// The platform's <see cref="SignInManager{TUser}"/>. Every way of signing in (password, two-factor code, recovery code, passkey)
/// ends in <see cref="SignInWithClaimsAsync(AdminUser, AuthenticationProperties?, IEnumerable{Claim})"/>, so this is the one place that
/// stamps the sign-in time (<see cref="AdminSession.SignedInAtClaim"/>) used by the absolute session lifetime.
/// </summary>
internal sealed class AdminSignInManager(
    UserManager<AdminUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<AdminUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<AdminUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<AdminUser> confirmation,
    TimeProvider time)
    : SignInManager<AdminUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    /// <summary>
    /// After a correct password: signs the user in, or (two-factor on, browser not remembered) stores the pending
    /// two-factor sign-in and returns <see cref="SignInResult.TwoFactorRequired"/>.
    /// </summary>
    /// <param name="user">The user whose password was just checked.</param>
    /// <param name="rememberMe">Whether the session cookie persists.</param>
    /// <returns>The result.</returns>
    public Task<SignInResult> SignInAfterPasswordAsync(AdminUser user, bool rememberMe) =>
        SignInOrTwoFactorAsync(user, rememberMe);

    /// <inheritdoc />
    public override Task SignInWithClaimsAsync(AdminUser user, AuthenticationProperties? authenticationProperties, IEnumerable<Claim> additionalClaims)
    {
        var claims = additionalClaims.ToList();
        if (!claims.Any(c => c.Type == AdminSession.SignedInAtClaim))
        {
            claims.Add(AdminSession.CreateSignedInAt(time));
        }

        // Identity names the method "amr"; the platform keeps the standard claim type across session refreshes.
        if (!claims.Any(c => c.Type == ClaimTypes.AuthenticationMethod) && claims.FirstOrDefault(c => c.Type == "amr") is { } amr)
        {
            claims.Add(new Claim(ClaimTypes.AuthenticationMethod, amr.Value));
        }

        return base.SignInWithClaimsAsync(user, authenticationProperties, claims);
    }
}
