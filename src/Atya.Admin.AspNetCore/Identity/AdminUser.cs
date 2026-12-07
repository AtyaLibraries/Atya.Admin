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

    /// <summary>Gets or sets when the user last signed in with a password, or <see langword="null"/> if never.</summary>
    public DateTimeOffset? LastSignInAt { get; set; }

    /// <summary>Gets or sets when the user was invited, or <see langword="null"/> if they were not (or accepted and cleared it).</summary>
    public DateTimeOffset? InvitedAt { get; set; }
}

/// <summary>
/// A role of the admin platform.
/// </summary>
public sealed class AdminRole : IdentityRole<Guid>
{
    /// <summary>Gets or sets what the role is for (at most 256 characters), or <see langword="null"/>.</summary>
    public string? Description { get; set; }
}
