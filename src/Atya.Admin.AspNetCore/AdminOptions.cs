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

    /// <summary>Gets the sign-in rate limit.</summary>
    public AdminLoginRateLimitOptions LoginRateLimit { get; } = new();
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
