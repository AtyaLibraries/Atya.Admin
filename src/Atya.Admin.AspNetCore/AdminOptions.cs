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
