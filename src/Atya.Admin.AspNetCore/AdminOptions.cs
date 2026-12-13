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

    /// <summary>Gets the Data Protection settings: where the encryption keys are kept and how they are encrypted.</summary>
    public AdminDataProtectionOptions DataProtection { get; } = new();

    /// <summary>Gets the reverse proxy settings.</summary>
    public AdminForwardedHeadersOptions ForwardedHeaders { get; } = new();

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

/// <summary>
/// Settings for the ASP.NET Core Data Protection keys, bound from <c>Admin:DataProtection</c>. The keys protect the session and
/// two-factor cookies and the invitation, password reset and email confirmation links.
/// </summary>
public sealed class AdminDataProtectionOptions
{
    /// <summary>The application name used when <see cref="ApplicationName"/> is not set.</summary>
    internal const string DefaultApplicationName = "Atya.Admin";

    /// <summary>
    /// Gets or sets whether the keys are kept in the admin database (<c>identity.data_protection_keys</c>), so they survive redeploys
    /// and are shared by every server. Default <see langword="true"/>. When <see langword="false"/>, the host configures Data Protection
    /// itself and the other options here are ignored.
    /// </summary>
    public bool PersistKeysToDatabase { get; set; } = true;

    /// <summary>
    /// Gets or sets the Data Protection application name. Every server of one app must use the same name; different apps on one
    /// database must use different names. Default <c>Atya.Admin</c>.
    /// </summary>
    public string ApplicationName { get; set; } = DefaultApplicationName;

    /// <summary>
    /// Gets or sets the path of a PFX file whose certificate encrypts the keys at rest. A relative path starts at the content root.
    /// Do not set it together with <see cref="CertificateThumbprint"/>.
    /// </summary>
    public string? CertificatePath { get; set; }

    /// <summary>Gets or sets the password of the PFX file. Never logged or returned.</summary>
    public string? CertificatePassword { get; set; }

    /// <summary>
    /// Gets or sets the thumbprint of a certificate in the machine's store (<c>CurrentUser\My</c>, then <c>LocalMachine\My</c>)
    /// that encrypts the keys at rest.
    /// </summary>
    public string? CertificateThumbprint { get; set; }

    internal bool HasCertificate => !string.IsNullOrWhiteSpace(CertificatePath) || !string.IsNullOrWhiteSpace(CertificateThumbprint);
}

/// <summary>
/// Reverse proxy settings, bound from <c>Admin:ForwardedHeaders</c>. They make the platform read the client's IP address and scheme
/// from <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c>. <c>X-Forwarded-Host</c> is never read: links use <c>Admin:PublicBaseUrl</c>.
/// </summary>
public sealed class AdminForwardedHeadersOptions
{
    /// <summary>Gets or sets whether forwarded headers are read. Default <see langword="false"/>.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets the IP addresses of the trusted proxies.</summary>
    public IList<string> KnownProxies { get; } = [];

    /// <summary>Gets the trusted proxy networks in CIDR notation, for example <c>10.0.0.0/8</c>.</summary>
    public IList<string> KnownNetworks { get; } = [];

    /// <summary>Gets or sets how many proxy hops are accepted. Default 1.</summary>
    public int ForwardLimit { get; set; } = 1;

    /// <summary>
    /// Gets or sets whether the headers of every sender are trusted (the two lists are ignored). Only for hosting where the app
    /// cannot be reached around the proxy. Default <see langword="false"/>.
    /// </summary>
    public bool TrustAllProxies { get; set; }
}
