using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Identity;

// The one-time tokens of emailed links are ASP.NET Core Identity's own data-protection tokens: this file holds no token format
// and no cryptography. Each kind of link has its own provider only so that it has its own name (the data-protection purpose)
// and lifetime. A token carries the user id, the purpose and the security stamp, so it dies when the stamp changes
// (a link is single-use when the flow updates the stamp).

/// <summary>Options of <see cref="InvitationTokenProvider"/>.</summary>
internal sealed class InvitationTokenProviderOptions : DataProtectionTokenProviderOptions;

/// <summary>Options of <see cref="PasswordResetTokenProvider"/>.</summary>
internal sealed class PasswordResetTokenProviderOptions : DataProtectionTokenProviderOptions;

/// <summary>Options of <see cref="EmailConfirmationTokenProvider"/>.</summary>
internal sealed class EmailConfirmationTokenProviderOptions : DataProtectionTokenProviderOptions;

/// <summary>Tokens of invitation links. Lifetime: <c>Admin:Security:InvitationLifetimeHours</c>.</summary>
internal sealed class InvitationTokenProvider(
    IDataProtectionProvider dataProtection,
    IOptions<InvitationTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AdminUser>> logger)
    : DataProtectorTokenProvider<AdminUser>(dataProtection, options, logger)
{
    public const string ProviderName = "AtyaInvitation";
}

/// <summary>Tokens of password reset links. Lifetime: <c>Admin:Security:PasswordResetLifetimeMinutes</c>.</summary>
internal sealed class PasswordResetTokenProvider(
    IDataProtectionProvider dataProtection,
    IOptions<PasswordResetTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AdminUser>> logger)
    : DataProtectorTokenProvider<AdminUser>(dataProtection, options, logger)
{
    public const string ProviderName = "AtyaPasswordReset";
}

/// <summary>Tokens of email verification links. Lifetime: <c>Admin:Security:EmailConfirmationLifetimeHours</c>.</summary>
internal sealed class EmailConfirmationTokenProvider(
    IDataProtectionProvider dataProtection,
    IOptions<EmailConfirmationTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AdminUser>> logger)
    : DataProtectorTokenProvider<AdminUser>(dataProtection, options, logger)
{
    public const string ProviderName = "AtyaEmailConfirmation";
}

/// <summary>Registers the three link token providers the way Identity registers its built-in ones.</summary>
internal static class AdminTokenProviderRegistration
{
    public static IdentityBuilder AddAdminLinkTokenProviders(this IdentityBuilder builder)
    {
        IServiceCollection services = builder.Services;
        services.AddOptions<InvitationTokenProviderOptions>().Configure<IOptions<AdminOptions>>((options, admin) =>
        {
            options.Name = InvitationTokenProvider.ProviderName;
            options.TokenLifespan = TimeSpan.FromHours(Math.Max(1, admin.Value.Security.InvitationLifetimeHours));
        });
        services.AddOptions<PasswordResetTokenProviderOptions>().Configure<IOptions<AdminOptions>>((options, admin) =>
        {
            options.Name = PasswordResetTokenProvider.ProviderName;
            options.TokenLifespan = TimeSpan.FromMinutes(Math.Max(1, admin.Value.Security.PasswordResetLifetimeMinutes));
        });
        services.AddOptions<EmailConfirmationTokenProviderOptions>().Configure<IOptions<AdminOptions>>((options, admin) =>
        {
            options.Name = EmailConfirmationTokenProvider.ProviderName;
            options.TokenLifespan = TimeSpan.FromHours(Math.Max(1, admin.Value.Security.EmailConfirmationLifetimeHours));
        });

        return builder
            .AddTokenProvider<InvitationTokenProvider>(InvitationTokenProvider.ProviderName)
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName)
            .AddTokenProvider<EmailConfirmationTokenProvider>(EmailConfirmationTokenProvider.ProviderName);
    }
}

/// <summary>The purposes tokens are issued for. A token only works for the purpose it was issued for.</summary>
internal static class AdminTokenPurposes
{
    public const string Invitation = "Invitation";

    /// <summary>Bound to the address, so a link sent to an old address cannot confirm a new one.</summary>
    public static string EmailConfirmation(AdminUser user) => "EmailConfirmation:" + user.NormalizedEmail;
}
