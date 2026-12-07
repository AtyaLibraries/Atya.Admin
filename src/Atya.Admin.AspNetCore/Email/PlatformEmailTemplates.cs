namespace Atya.Admin.Email;

/// <summary>
/// The emails the platform sends itself: invitations, password reset, email verification and security alerts.
/// Every template also gets <c>{{productName}}</c> and <c>{{recipientName}}</c> automatically, so they are not declared.
/// </summary>
internal static class PlatformEmailTemplates
{
    public const string Invitation = "admin.invitation";
    public const string PasswordReset = "admin.password-reset";
    public const string EmailVerification = "admin.email-verification";
    public const string NewSignIn = "admin.alert.new-sign-in";
    public const string PasswordChanged = "admin.alert.password-changed";
    public const string TwoFactorChanged = "admin.alert.two-factor-changed";
    public const string PasskeyChanged = "admin.alert.passkey-changed";
    public const string AccountDisabled = "admin.alert.account-disabled";
    public const string RecoveryCodes = "admin.alert.recovery-codes";

    public static IReadOnlyList<EmailTemplateDefinition> All { get; } =
    [
        new(
            Invitation,
            "Invitation",
            "{{inviterName}} invited you to {{productName}}",
            "<p>Hi {{recipientName}},</p>"
            + "<p>{{inviterName}} invited you to {{productName}}. Choose a password to finish setting up your account.</p>"
            + "<p><a href=\"{{link}}\">Accept the invitation</a></p>"
            + "<p>The link works once and expires on {{expiresAt}}. If you did not expect this, you can ignore this email.</p>",
            "Hi {{recipientName}},\n\n{{inviterName}} invited you to {{productName}}. Choose a password to finish setting up your account:\n{{link}}\n\nThe link works once and expires on {{expiresAt}}. If you did not expect this, you can ignore this email.",
            ["link", "inviterName", "expiresAt"]),
        new(
            PasswordReset,
            "Password reset",
            "Reset your {{productName}} password",
            "<p>Hi {{recipientName}},</p>"
            + "<p>Someone asked to reset the password of your {{productName}} account. If it was you, choose a new password here:</p>"
            + "<p><a href=\"{{link}}\">Reset your password</a></p>"
            + "<p>The link works once and expires on {{expiresAt}}. If it was not you, ignore this email: your password stays as it is.</p>",
            "Hi {{recipientName}},\n\nSomeone asked to reset the password of your {{productName}} account. If it was you, choose a new password here:\n{{link}}\n\nThe link works once and expires on {{expiresAt}}. If it was not you, ignore this email: your password stays as it is.",
            ["link", "expiresAt"]),
        new(
            EmailVerification,
            "Email verification",
            "Confirm your email address for {{productName}}",
            "<p>Hi {{recipientName}},</p>"
            + "<p>Please confirm that this email address belongs to you:</p>"
            + "<p><a href=\"{{link}}\">Confirm my email address</a></p>"
            + "<p>The link expires on {{expiresAt}}. If you did not ask for this, you can ignore this email.</p>",
            "Hi {{recipientName}},\n\nPlease confirm that this email address belongs to you:\n{{link}}\n\nThe link expires on {{expiresAt}}. If you did not ask for this, you can ignore this email.",
            ["link", "expiresAt"]),
        new(
            NewSignIn,
            "New sign-in alert",
            "New sign-in to your {{productName}} account",
            "<p>Hi {{recipientName}},</p>"
            + "<p>Your {{productName}} account was just signed in to from a browser we have not seen before.</p>"
            + "<p>Time: {{time}}<br>Address: {{ip}}<br>Browser: {{browser}}</p>"
            + "<p>If this was you, there is nothing to do. If not, change your password now and end your other sessions.</p>",
            "Hi {{recipientName}},\n\nYour {{productName}} account was just signed in to from a browser we have not seen before.\n\nTime: {{time}}\nAddress: {{ip}}\nBrowser: {{browser}}\n\nIf this was you, there is nothing to do. If not, change your password now and end your other sessions.",
            ["time", "ip", "browser"]),
        new(
            PasswordChanged,
            "Password changed alert",
            "Your {{productName}} password was changed",
            "<p>Hi {{recipientName}},</p>"
            + "<p>The password of your {{productName}} account was changed on {{time}}.</p>"
            + "<p>If this was not you, contact an administrator right away.</p>",
            "Hi {{recipientName}},\n\nThe password of your {{productName}} account was changed on {{time}}.\n\nIf this was not you, contact an administrator right away.",
            ["time"]),
        new(
            TwoFactorChanged,
            "Two-factor change alert",
            "Two-factor sign-in was {{state}} on your {{productName}} account",
            "<p>Hi {{recipientName}},</p>"
            + "<p>Two-factor sign-in was {{state}} on your {{productName}} account on {{time}}.</p>"
            + "<p>If this was not you, contact an administrator right away.</p>",
            "Hi {{recipientName}},\n\nTwo-factor sign-in was {{state}} on your {{productName}} account on {{time}}.\n\nIf this was not you, contact an administrator right away.",
            ["state", "time"]),
        new(
            PasskeyChanged,
            "Passkey change alert",
            "A passkey was {{action}} on your {{productName}} account",
            "<p>Hi {{recipientName}},</p>"
            + "<p>The passkey \"{{name}}\" was {{action}} on your {{productName}} account on {{time}}.</p>"
            + "<p>If this was not you, contact an administrator right away.</p>",
            "Hi {{recipientName}},\n\nThe passkey \"{{name}}\" was {{action}} on your {{productName}} account on {{time}}.\n\nIf this was not you, contact an administrator right away.",
            ["action", "name", "time"]),
        new(
            AccountDisabled,
            "Account disabled alert",
            "Your {{productName}} account was disabled",
            "<p>Hi {{recipientName}},</p>"
            + "<p>Your {{productName}} account was disabled on {{time}}. You can no longer sign in.</p>"
            + "<p>If you think this is a mistake, contact an administrator.</p>",
            "Hi {{recipientName}},\n\nYour {{productName}} account was disabled on {{time}}. You can no longer sign in.\n\nIf you think this is a mistake, contact an administrator.",
            ["time"]),
        new(
            RecoveryCodes,
            "New recovery codes alert",
            "New recovery codes for your {{productName}} account",
            "<p>Hi {{recipientName}},</p>"
            + "<p>New two-factor recovery codes were created for your {{productName}} account on {{time}}. The old codes no longer work.</p>"
            + "<p>If this was not you, contact an administrator right away.</p>",
            "Hi {{recipientName}},\n\nNew two-factor recovery codes were created for your {{productName}} account on {{time}}. The old codes no longer work.\n\nIf this was not you, contact an administrator right away.",
            ["time"]),
    ];
}
