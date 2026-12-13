using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Atya.Admin;

/// <summary>The warnings raised so far in this process. A warning stays until the app restarts.</summary>
internal sealed partial class AdminConfigurationWarnings(ILogger<AdminConfigurationWarnings> logger) : IAdminConfigurationWarnings
{
    public static readonly AdminConfigurationWarning UnencryptedKeys = new(
        "ADMW001",
        "The encryption keys are stored in the database without a certificate, so anyone who can read the database or a backup can forge sessions and links.",
        "Set 'Admin:DataProtection:CertificatePath' and 'CertificatePassword', or 'CertificateThumbprint'.");

    public static readonly AdminConfigurationWarning NoPublicBaseUrl = new(
        "ADMW002",
        "'Admin:PublicBaseUrl' is not set, so links in emails follow the Host header of the request.",
        "Set 'Admin:PublicBaseUrl' to the address people use, for example https://admin.example.com.");

    public static readonly AdminConfigurationWarning BootstrapPasswordLeft = new(
        "ADMW003",
        "The bootstrap password is still in the configuration although users exist.",
        "Remove 'Admin:Bootstrap:Password' from the configuration and secret store.");

    public static readonly AdminConfigurationWarning SuperAdminsWithoutTwoFactor = new(
        "ADMW004",
        "Super-admins may sign in with a password only.",
        "Set 'Admin:Security:RequireTwoFactorForSuperAdmins' to true.");

    public static readonly AdminConfigurationWarning MigrationsOnStartup = new(
        "ADMW005",
        "Database migrations are applied at startup, so the app's database user can change the schema and several servers may migrate at once.",
        "Apply the SQL scripts before deploying and remove 'Admin:Database:ApplyMigrationsOnStartup'.");

    public static readonly AdminConfigurationWarning IgnoredForwardedHeaders = new(
        "ADMW006",
        "A request arrived with X-Forwarded-For but forwarded headers are off, so the sign-in limit, the audit log and sessions see the proxy's address.",
        "Set 'Admin:ForwardedHeaders:Enabled' to true and list the proxy in 'KnownProxies' or 'KnownNetworks'.");

    public static readonly AdminConfigurationWarning PlainHttp = new(
        "ADMW007",
        "A request arrived over plain HTTP, so the session cookie is not marked Secure.",
        "Serve the app over HTTPS. Behind a proxy that ends TLS, enable 'Admin:ForwardedHeaders'.");

    // The kinds noticed while handling requests; the rest are found at startup.
    private static readonly string[] RuntimeCodes = [IgnoredForwardedHeaders.Code, PlainHttp.Code];

    private readonly Lock gate = new();
    private volatile AdminConfigurationWarning[] raised = [];

    public IReadOnlyList<AdminConfigurationWarning> Current => raised;

    public bool IsRaised(AdminConfigurationWarning warning) => Array.IndexOf(raised, warning) >= 0;

    /// <summary>Adds the warning and logs it, the first time only.</summary>
    public void Raise(AdminConfigurationWarning warning)
    {
        lock (gate)
        {
            if (IsRaised(warning))
            {
                return;
            }

            raised =
            [
                .. raised.Append(warning)
                    .OrderByDescending(item => RuntimeCodes.Contains(item.Code))
                    .ThenBy(item => item.Code, StringComparer.Ordinal),
            ];
        }

        LogWarningRaised(logger, warning.Code, warning.Message, warning.Action);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Code}: {Problem} {Action}")]
    private static partial void LogWarningRaised(ILogger logger, string code, string problem, string action);
}

/// <summary>
/// Degraded, with the codes, while any configuration warning applies. Degraded keeps the ready probe at HTTP 200,
/// so the server stays in the load balancer.
/// </summary>
internal sealed class AdminConfigurationHealthCheck(AdminConfigurationWarnings warnings) : IHealthCheck
{
    public const string Name = "admin-configuration";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AdminConfigurationWarning> current = warnings.Current;
        return Task.FromResult(current.Count == 0
            ? HealthCheckResult.Healthy("No configuration warnings.")
            : HealthCheckResult.Degraded($"Configuration warnings: {string.Join(", ", current.Select(warning => warning.Code))}"));
    }
}
