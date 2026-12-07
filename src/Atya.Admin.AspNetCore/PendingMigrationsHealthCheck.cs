using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Atya.Admin;

/// <summary>
/// The schemas that had pending migrations at startup while migrations were off. Written once by the startup service.
/// </summary>
internal sealed class PendingMigrationsState
{
    private volatile string[] _schemas = [];

    public IReadOnlyList<string> Schemas => _schemas;

    public void Set(IEnumerable<string> schemas) => _schemas = [.. schemas];
}

/// <summary>
/// Reports Unhealthy while the startup check found pending migrations (migrations off). Part of the ready probe only.
/// </summary>
internal sealed class PendingMigrationsHealthCheck(PendingMigrationsState state) : IHealthCheck
{
    public const string Name = "migrations";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> pending = state.Schemas;
        return Task.FromResult(pending.Count == 0
            ? HealthCheckResult.Healthy("No pending migrations.")
            : new HealthCheckResult(context.Registration.FailureStatus, $"Pending migrations: {string.Join(", ", pending)}"));
    }
}
