using System.Security.Cryptography;
using System.Text;
using Atya.Admin.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Identity;

/// <summary>
/// Spots a sign-in from a browser the user has not signed in from before. A browser is recognised by a long-lived cookie with a random id;
/// the user's known ids are stored hashed (at most 20, newest first) in <c>AspNetUserTokens</c>. The very first sign-in of a user does not alert.
/// </summary>
internal sealed class AdminSignInNotifier(
    UserManager<AdminUser> users,
    IAdminAccountEmails emails,
    IHttpContextAccessor httpContext,
    TimeProvider time)
{
    /// <summary>The cookie holding the browser's random id.</summary>
    public const string DeviceCookieName = ".AtyaAdmin.Device";

    internal const string TokenProvider = "AtyaAdmin";
    internal const string TokenName = "known-devices";
    internal const int MaxKnownDevices = 20;

    private static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(400);

    /// <summary>Call after every successful sign-in, once the user is signed in.</summary>
    /// <param name="user">The user who signed in.</param>
    /// <returns>A task that completes when the device is recorded and any alert queued.</returns>
    public async Task OnSignedInAsync(AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        HttpContext? context = httpContext.HttpContext;
        if (context is null)
        {
            return;
        }

        string? deviceId = context.Request.Cookies[DeviceCookieName];
        if (string.IsNullOrEmpty(deviceId) || deviceId.Length > 128)
        {
            deviceId = Base64UrlRandom();
            context.Response.Cookies.Append(
                DeviceCookieName,
                deviceId,
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Strict,
                    Secure = context.Request.IsHttps,
                    IsEssential = true,
                    Path = "/",
                    Expires = time.GetUtcNow() + CookieLifetime,
                });
        }

        string hash = Hash(deviceId);
        string? stored = await users.GetAuthenticationTokenAsync(user, TokenProvider, TokenName).ConfigureAwait(false);
        List<string> known = string.IsNullOrEmpty(stored) ? [] : [.. stored.Split(',', StringSplitOptions.RemoveEmptyEntries)];

        bool firstEver = known.Count == 0;
        int index = known.IndexOf(hash);
        if (index == 0)
        {
            return; // the browser used last time
        }

        if (index > 0)
        {
            known.RemoveAt(index);
        }

        known.Insert(0, hash);
        if (known.Count > MaxKnownDevices)
        {
            known.RemoveRange(MaxKnownDevices, known.Count - MaxKnownDevices);
        }

        await users.SetAuthenticationTokenAsync(user, TokenProvider, TokenName, string.Join(',', known)).ConfigureAwait(false);

        if (index < 0 && !firstEver)
        {
            await emails.SendNewSignInAlertAsync(user).ConfigureAwait(false);
        }
    }

    private static string Base64UrlRandom() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Hash(string deviceId) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(deviceId)));
}
