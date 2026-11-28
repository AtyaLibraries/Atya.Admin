using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Identity;

/// <summary>
/// A user of the admin platform.
/// </summary>
public sealed class AdminUser : IdentityUser<Guid>
{
    /// <summary>Gets or sets the name shown in the admin UI.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Gets or sets when the user was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A role of the admin platform.
/// </summary>
public sealed class AdminRole : IdentityRole<Guid>
{
}
