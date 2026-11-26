namespace Atya.Admin;

/// <summary>
/// Database settings for the Atya Admin platform.
/// </summary>
public sealed class AdminDatabaseOptions
{
    /// <summary>
    /// The default name of the connection string read from <c>ConnectionStrings</c>.
    /// </summary>
    public const string DefaultConnectionStringName = "Admin";

    /// <summary>
    /// Gets or sets the PostgreSQL connection string.
    /// </summary>
    public string? ConnectionString { get; set; }
}
