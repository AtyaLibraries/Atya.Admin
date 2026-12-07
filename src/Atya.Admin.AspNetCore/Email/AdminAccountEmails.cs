using System.Collections.Concurrent;
using System.Globalization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Email;

/// <summary>
/// Sends the account emails of the platform (invitation, password reset, email verification, security alerts) through
/// <see cref="IAdminEmailSender"/>. Links and codes only ever live in the email values: they are never logged, audited or stored.
/// Sending never fails the caller; a problem is logged without values.
/// </summary>
public interface IAdminAccountEmails
{
    /// <summary>Sends the invitation with a new one-time link (valid for <c>Admin:Security:InvitationLifetimeHours</c>).</summary>
    /// <param name="user">The invited user.</param>
    /// <param name="inviterName">The name of the person who invites.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendInvitationAsync(AdminUser user, string inviterName, CancellationToken cancellationToken = default);

    /// <summary>Sends the password reset link (valid for <c>Admin:Security:PasswordResetLifetimeMinutes</c>).</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendPasswordResetAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Counts one verification email for the user: at most 3 per 10 minutes. Call it before <see cref="SendVerificationAsync"/> where the limit applies.</summary>
    /// <param name="user">The user.</param>
    /// <returns><see langword="false"/> when the user already had 3 in the last 10 minutes.</returns>
    bool TryAcquireVerification(AdminUser user);

    /// <summary>Sends the email verification link for the user's current address (valid for <c>Admin:Security:EmailConfirmationLifetimeHours</c>).</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendVerificationAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Alert: the password was changed.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendPasswordChangedAlertAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Alert: two-factor sign-in was turned on or off.</summary>
    /// <param name="user">The user.</param>
    /// <param name="enabled">The new state.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendTwoFactorChangedAlertAsync(AdminUser user, bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Alert: a passkey was added or removed (skipped when the setting <c>email.alerts.passkeys</c> is off).</summary>
    /// <param name="user">The user.</param>
    /// <param name="added"><see langword="true"/> for added, <see langword="false"/> for removed.</param>
    /// <param name="passkeyName">The passkey's name.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendPasskeyChangedAlertAsync(AdminUser user, bool added, string passkeyName, CancellationToken cancellationToken = default);

    /// <summary>Alert: the account was disabled.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendAccountDisabledAlertAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Alert: new recovery codes were created.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendRecoveryCodesAlertAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Alert: a sign-in from a browser not seen before (skipped when the setting <c>email.alerts.new-sign-in</c> is off).</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendNewSignInAlertAsync(AdminUser user, CancellationToken cancellationToken = default);
}

/// <summary>Counts verification emails per user in memory: at most <see cref="Max"/> per <see cref="Window"/>.</summary>
internal sealed class AdminVerificationThrottle(TimeProvider time)
{
    internal const int Max = 3;
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<Guid, List<DateTimeOffset>> attempts = new();

    public bool TryAcquire(Guid userId)
    {
        DateTimeOffset now = time.GetUtcNow();
        if (attempts.Count > 1000)
        {
            foreach ((Guid key, List<DateTimeOffset> value) in attempts)
            {
                lock (value)
                {
                    if (value.TrueForAll(t => now - t >= Window))
                    {
                        attempts.TryRemove(key, out _);
                    }
                }
            }
        }

        List<DateTimeOffset> list = attempts.GetOrAdd(userId, _ => []);
        lock (list)
        {
            list.RemoveAll(t => now - t >= Window);
            if (list.Count >= Max)
            {
                return false;
            }

            list.Add(now);
            return true;
        }
    }
}

internal sealed partial class AdminAccountEmails(
    UserManager<AdminUser> users,
    IAdminEmailSender sender,
    IAdminSettings settings,
    IHttpContextAccessor httpContext,
    IOptions<AdminOptions> options,
    TimeProvider time,
    AdminVerificationThrottle throttle,
    ILogger<AdminAccountEmails> logger) : IAdminAccountEmails
{
    internal const string NewSignInSetting = "email.alerts.new-sign-in";
    internal const string PasskeysSetting = "email.alerts.passkeys";

    public async ValueTask SendInvitationAsync(AdminUser user, string inviterName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        string token = await users.GenerateUserTokenAsync(user, InvitationTokenProvider.Name, AdminTokenPurposes.Invitation).ConfigureAwait(false);
        TimeSpan lifetime = TimeSpan.FromHours(Math.Max(1, options.Value.Security.InvitationLifetimeHours));
        await SendAsync(
            PlatformEmailTemplates.Invitation,
            user,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["link"] = Link("accept-invite", user, token),
                ["inviterName"] = inviterName,
                ["expiresAt"] = Format(time.GetUtcNow() + lifetime),
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask SendPasswordResetAsync(AdminUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        string token = await users.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
        TimeSpan lifetime = TimeSpan.FromMinutes(Math.Max(1, options.Value.Security.PasswordResetLifetimeMinutes));
        await SendAsync(
            PlatformEmailTemplates.PasswordReset,
            user,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["link"] = Link("reset-password", user, token),
                ["expiresAt"] = Format(time.GetUtcNow() + lifetime),
            },
            cancellationToken).ConfigureAwait(false);
    }

    public bool TryAcquireVerification(AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return throttle.TryAcquire(user.Id);
    }

    public async ValueTask SendVerificationAsync(AdminUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        string token = await users.GenerateUserTokenAsync(user, EmailConfirmationTokenProvider.Name, AdminTokenPurposes.EmailConfirmation(user)).ConfigureAwait(false);
        TimeSpan lifetime = TimeSpan.FromHours(Math.Max(1, options.Value.Security.EmailConfirmationLifetimeHours));
        await SendAsync(
            PlatformEmailTemplates.EmailVerification,
            user,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["link"] = Link("confirm-email", user, token),
                ["expiresAt"] = Format(time.GetUtcNow() + lifetime),
            },
            cancellationToken).ConfigureAwait(false);
    }

    public ValueTask SendPasswordChangedAlertAsync(AdminUser user, CancellationToken cancellationToken = default) =>
        SendAsync(PlatformEmailTemplates.PasswordChanged, user, Values(("time", Now())), cancellationToken);

    public ValueTask SendTwoFactorChangedAlertAsync(AdminUser user, bool enabled, CancellationToken cancellationToken = default) =>
        SendAsync(PlatformEmailTemplates.TwoFactorChanged, user, Values(("state", enabled ? "turned on" : "turned off"), ("time", Now())), cancellationToken);

    public async ValueTask SendPasskeyChangedAlertAsync(AdminUser user, bool added, string passkeyName, CancellationToken cancellationToken = default)
    {
        if (!await IsOnAsync(PasskeysSetting, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await SendAsync(
            PlatformEmailTemplates.PasskeyChanged,
            user,
            Values(("action", added ? "added" : "removed"), ("name", passkeyName), ("time", Now())),
            cancellationToken).ConfigureAwait(false);
    }

    public ValueTask SendAccountDisabledAlertAsync(AdminUser user, CancellationToken cancellationToken = default) =>
        SendAsync(PlatformEmailTemplates.AccountDisabled, user, Values(("time", Now())), cancellationToken);

    public ValueTask SendRecoveryCodesAlertAsync(AdminUser user, CancellationToken cancellationToken = default) =>
        SendAsync(PlatformEmailTemplates.RecoveryCodes, user, Values(("time", Now())), cancellationToken);

    public async ValueTask SendNewSignInAlertAsync(AdminUser user, CancellationToken cancellationToken = default)
    {
        if (!await IsOnAsync(NewSignInSetting, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        HttpContext? context = httpContext.HttpContext;
        string ip = context?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        string browser = DescribeBrowser(context?.Request.Headers.UserAgent.ToString());
        await SendAsync(
            PlatformEmailTemplates.NewSignIn,
            user,
            Values(("time", Now()), ("ip", ip), ("browser", browser)),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A short, readable "Chrome on Windows" from a user agent; never the raw header.</summary>
    internal static string DescribeBrowser(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "an unknown browser";
        }

        string browser =
            Has(userAgent, "Edg/") || Has(userAgent, "Edge/") ? "Edge"
            : Has(userAgent, "OPR/") || Has(userAgent, "Opera") ? "Opera"
            : Has(userAgent, "Firefox/") ? "Firefox"
            : Has(userAgent, "Chrome/") || Has(userAgent, "CriOS/") ? "Chrome"
            : Has(userAgent, "Safari/") ? "Safari"
            : "an unknown browser";
        string? system =
            Has(userAgent, "Windows") ? "Windows"
            : Has(userAgent, "Android") ? "Android"
            : Has(userAgent, "iPhone") || Has(userAgent, "iPad") ? "iOS"
            : Has(userAgent, "Mac OS X") || Has(userAgent, "Macintosh") ? "macOS"
            : Has(userAgent, "Linux") ? "Linux"
            : null;
        return system is null ? browser : $"{browser} on {system}";
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    /// <summary>A switch the Email module declares; when no module declares it, the alert is on (the no-op sender sends nothing anyway).</summary>
    private async ValueTask<bool> IsOnAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await settings.GetAsync<bool>(key, cancellationToken).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            return true;
        }
    }

    private string Link(string page, AdminUser user, string token)
    {
        HttpContext? context = httpContext.HttpContext;
        string baseUrl = AdminLinks.BaseUrl(options.Value, context);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{baseUrl}{AdminEndpointRouteBuilderExtensions.UiPath}/{page}?user={Uri.EscapeDataString(user.Id.ToString())}&token={Uri.EscapeDataString(token)}");
    }

    private string Now() => Format(time.GetUtcNow());

    private static string Format(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    private static Dictionary<string, string> Values(params (string Key, string Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    private async ValueTask SendAsync(string template, AdminUser user, Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        try
        {
            await sender.SendAsync(new AdminEmail(template, user.Email, user.DisplayName, values), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Never log the exception or the values: they may hold a one-time link.
            LogNotQueued(logger, template, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The '{Template}' email could not be queued ({ErrorType}). The request was not affected.")]
    private static partial void LogNotQueued(ILogger logger, string template, string errorType);
}

/// <summary>Builds the absolute links in emails.</summary>
internal static class AdminLinks
{
    /// <summary>The base URL without a trailing slash: <c>Admin:PublicBaseUrl</c>, else the scheme and host of the current request.</summary>
    public static string BaseUrl(AdminOptions options, HttpContext? context)
    {
        if (TryNormalize(options.PublicBaseUrl, out string? configured))
        {
            return configured;
        }

        HttpRequest request = context?.Request
            ?? throw new InvalidOperationException("Set 'Admin:PublicBaseUrl' to send emails outside a request.");
        return $"{request.Scheme}://{request.Host}";
    }

    /// <summary>True when <paramref name="value"/> is an absolute http or https URL; <paramref name="normalized"/> is its origin and path without a trailing slash.</summary>
    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return false;
        }

        normalized = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return true;
    }
}
