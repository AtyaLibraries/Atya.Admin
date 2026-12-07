using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Identity;

/// <summary>
/// A one-time-token provider with its own lifetime. Like Identity's data-protection provider, a token carries the creation time,
/// the user id, the purpose and the security stamp, so it dies when the stamp changes (a link is single-use when the flow updates the stamp).
/// Unlike it, time comes from <see cref="TimeProvider"/>, so tests can move the clock.
/// </summary>
internal abstract class AdminTokenProvider : IUserTwoFactorTokenProvider<AdminUser>
{
    private readonly IDataProtector protector;
    private readonly TimeProvider time;

    protected AdminTokenProvider(IDataProtectionProvider dataProtection, TimeProvider time, string name)
    {
        protector = dataProtection.CreateProtector("Atya.Admin.Identity.Tokens", name);
        this.time = time;
    }

    protected abstract TimeSpan Lifetime { get; }

    public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<AdminUser> manager, AdminUser user) => Task.FromResult(false);

    public async Task<string> GenerateAsync(string purpose, UserManager<AdminUser> manager, AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(user);

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(time.GetUtcNow().UtcTicks);
            writer.Write(await manager.GetUserIdAsync(user).ConfigureAwait(false));
            writer.Write(purpose ?? string.Empty);
            writer.Write(manager.SupportsUserSecurityStamp ? await manager.GetSecurityStampAsync(user).ConfigureAwait(false) ?? string.Empty : string.Empty);
        }

        return Convert.ToBase64String(protector.Protect(stream.ToArray()));
    }

    public async Task<bool> ValidateAsync(string purpose, string token, UserManager<AdminUser> manager, AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(user);

        try
        {
            byte[] unprotected = protector.Unprotect(Convert.FromBase64String(token));
            using var reader = new BinaryReader(new MemoryStream(unprotected), System.Text.Encoding.UTF8);
            var created = new DateTimeOffset(reader.ReadInt64(), TimeSpan.Zero);
            if (created + Lifetime < time.GetUtcNow())
            {
                return false;
            }

            if (!string.Equals(reader.ReadString(), await manager.GetUserIdAsync(user).ConfigureAwait(false), StringComparison.Ordinal)
                || !string.Equals(reader.ReadString(), purpose ?? string.Empty, StringComparison.Ordinal))
            {
                return false;
            }

            string stamp = reader.ReadString();
            if (reader.PeekChar() != -1)
            {
                return false;
            }

            string current = manager.SupportsUserSecurityStamp ? await manager.GetSecurityStampAsync(user).ConfigureAwait(false) ?? string.Empty : string.Empty;
            return string.Equals(stamp, current, StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or EndOfStreamException or ArgumentException or OverflowException)
        {
            return false; // not a token this app issued, or damaged
        }
    }
}

/// <summary>Tokens of invitation links. Lifetime: <c>Admin:Security:InvitationLifetimeHours</c>.</summary>
internal sealed class InvitationTokenProvider(IDataProtectionProvider dataProtection, TimeProvider time, IOptions<AdminOptions> options)
    : AdminTokenProvider(dataProtection, time, Name)
{
    public const string Name = "AtyaInvitation";

    protected override TimeSpan Lifetime => TimeSpan.FromHours(Math.Max(1, options.Value.Security.InvitationLifetimeHours));
}

/// <summary>Tokens of password reset links. Lifetime: <c>Admin:Security:PasswordResetLifetimeMinutes</c>.</summary>
internal sealed class PasswordResetTokenProvider(IDataProtectionProvider dataProtection, TimeProvider time, IOptions<AdminOptions> options)
    : AdminTokenProvider(dataProtection, time, Name)
{
    public const string Name = "AtyaPasswordReset";

    protected override TimeSpan Lifetime => TimeSpan.FromMinutes(Math.Max(1, options.Value.Security.PasswordResetLifetimeMinutes));
}

/// <summary>Tokens of email verification links. Lifetime: <c>Admin:Security:EmailConfirmationLifetimeHours</c>.</summary>
internal sealed class EmailConfirmationTokenProvider(IDataProtectionProvider dataProtection, TimeProvider time, IOptions<AdminOptions> options)
    : AdminTokenProvider(dataProtection, time, Name)
{
    public const string Name = "AtyaEmailConfirmation";

    protected override TimeSpan Lifetime => TimeSpan.FromHours(Math.Max(1, options.Value.Security.EmailConfirmationLifetimeHours));
}

/// <summary>The purposes tokens are issued for. A token only works for the purpose it was issued for.</summary>
internal static class AdminTokenPurposes
{
    public const string Invitation = "Invitation";

    /// <summary>Bound to the address, so a link sent to an old address cannot confirm a new one.</summary>
    public static string EmailConfirmation(AdminUser user) => "EmailConfirmation:" + user.NormalizedEmail;
}
