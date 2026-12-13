namespace Atya.Admin;

/// <summary>
/// Settings for the Atya Admin platform, bound from the <c>Admin</c> configuration section.
/// </summary>
public sealed class AdminOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Admin";

    /// <summary>Gets database behaviour settings.</summary>
    public AdminDatabaseBehaviorOptions Database { get; } = new();

    /// <summary>Gets the first-administrator settings.</summary>
    public AdminBootstrapOptions Bootstrap { get; } = new();

    /// <summary>Gets the security settings: session timeouts and the sign-in rate limit.</summary>
    public AdminSecurityOptions Security { get; } = new();

    /// <summary>
    /// Gets or sets the public base URL of the app, for example <c>https://admin.example.com</c>, used for the links in emails
    /// (invitations, password reset, email verification). When not set, the scheme and host of the current request are used;
    /// set it in production so a forged <c>Host</c> header cannot change where the links point.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>
    /// Gets or sets how long a server may keep using cached setting values and email template customisations before it reads
    /// them again, in seconds. A change made on the same server applies at once; with several servers, the others see it within this time.
    /// Default 30; 0 turns the cache off.
    /// </summary>
    public int CacheRefreshSeconds { get; set; } = 30;
}

/// <summary>
/// Security settings, bound from <c>Admin:Security</c>.
/// </summary>
public sealed class AdminSecurityOptions
{
    /// <summary>Gets or sets how long a session may stay idle before it ends (sliding). Default 30 minutes.</summary>
    public int IdleTimeoutMinutes { get; set; } = 30;

    /// <summary>Gets or sets how long after signing in a session ends regardless of activity. Default 12 hours.</summary>
    public int AbsoluteSessionHours { get; set; } = 12;

    /// <summary>Gets or sets how many days a revoked or expired session record is kept before it is deleted. Default 30.</summary>
    public int SessionRetentionDays { get; set; } = 30;

    /// <summary>Gets the sign-in rate limit.</summary>
    public AdminLoginRateLimitOptions LoginRateLimit { get; } = new();

    /// <summary>
    /// Gets or sets whether members of the <c>super-admin</c> role must use two-factor sign-in or a passkey.
    /// When <see langword="true"/>, a super-admin with neither gets no permissions until they set one up (the account endpoints keep working).
    /// Default <see langword="false"/>; turn it on in production.
    /// </summary>
    public bool RequireTwoFactorForSuperAdmins { get; set; }

    /// <summary>Gets the passkey settings.</summary>
    public AdminPasskeyOptions Passkeys { get; } = new();

    /// <summary>Gets or sets how long an invitation link works, in hours. Default 72.</summary>
    public int InvitationLifetimeHours { get; set; } = 72;

    /// <summary>Gets or sets how long a password reset link works, in minutes. Default 60.</summary>
    public int PasswordResetLifetimeMinutes { get; set; } = 60;

    /// <summary>Gets or sets how long an email verification link works, in hours. Default 24.</summary>
    public int EmailConfirmationLifetimeHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets whether a user must confirm their email address before signing in. Default <see langword="false"/>.
    /// When on, an unconfirmed user who enters the right password is refused and gets a new verification email.
    /// </summary>
    public bool RequireConfirmedEmail { get; set; }
}

/// <summary>
/// Passkey settings, bound from <c>Admin:Security:Passkeys</c>.
/// </summary>
public sealed class AdminPasskeyOptions
{
    /// <summary>
    /// Gets or sets the relying party id (the domain passkeys are bound to). When not set, the request host is used.
    /// Set it when the app is served from several host names that must share passkeys.
    /// </summary>
    public string? ServerName { get; set; }
}

/// <summary>
/// Fixed-window sign-in rate limit per client IP address, bound from <c>Admin:Security:LoginRateLimit</c>.
/// </summary>
public sealed class AdminLoginRateLimitOptions
{
    /// <summary>Gets or sets how many sign-in attempts one IP address may make per window. Default 10.</summary>
    public int PermitLimit { get; set; } = 10;

    /// <summary>Gets or sets the window length in seconds. Default 60.</summary>
    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// Database behaviour settings.
/// </summary>
public sealed class AdminDatabaseBehaviorOptions
{
    /// <summary>
    /// Gets or sets whether pending migrations are applied at startup.
    /// When not set, migrations are applied in the Development environment only.
    /// </summary>
    public bool? ApplyMigrationsOnStartup { get; set; }
}

/// <summary>
/// The first administrator, created only when the user table is empty.
/// Store the password in user secrets or a secret store, never in appsettings.json.
/// </summary>
public sealed class AdminBootstrapOptions
{
    /// <summary>Gets or sets the e-mail (also the user name) of the first administrator.</summary>
    public string? Email { get; set; }

    /// <summary>Gets or sets the initial password of the first administrator.</summary>
    public string? Password { get; set; }

    /// <summary>Gets or sets the display name of the first administrator.</summary>
    public string? DisplayName { get; set; }

    internal bool IsConfigured => !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(Password);
}
