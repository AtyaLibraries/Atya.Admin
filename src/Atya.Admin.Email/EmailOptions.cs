namespace Atya.Admin.Email;

/// <summary>How the SMTP connection is secured (<c>Admin:Email:Smtp:Security</c>).</summary>
public enum EmailSecurity
{
    /// <summary>Connect in plain text, then upgrade with STARTTLS (required). The default; usually port 587.</summary>
    StartTls,

    /// <summary>TLS from the first byte, usually port 465.</summary>
    SslOnConnect,

    /// <summary>No encryption. Only for a trusted local relay or a test server.</summary>
    None,
}

/// <summary>The <c>Admin:Email</c> configuration section. Secrets live here (user secrets, environment variables or a vault), never in settings.</summary>
public sealed class EmailOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Admin:Email";

    /// <summary>Gets the SMTP connection.</summary>
    public SmtpOptions Smtp { get; } = new();
}

/// <summary>The <c>Admin:Email:Smtp</c> configuration section.</summary>
public sealed class SmtpOptions
{
    /// <summary>Gets or sets the SMTP host. Without it email is not configured and every send is logged as <c>skipped</c>.</summary>
    public string? Host { get; set; }

    /// <summary>Gets or sets the SMTP port (default 587).</summary>
    public int Port { get; set; } = 587;

    /// <summary>Gets or sets how the connection is secured (default <see cref="EmailSecurity.StartTls"/>).</summary>
    public EmailSecurity Security { get; set; } = EmailSecurity.StartTls;

    /// <summary>Gets or sets the user name; without it the client does not authenticate.</summary>
    public string? UserName { get; set; }

    /// <summary>Gets or sets the password. Never logged, stored or returned.</summary>
    public string? Password { get; set; }

    /// <summary>Gets a value indicating whether a host is configured.</summary>
    internal bool IsConfigured => !string.IsNullOrWhiteSpace(Host);
}
