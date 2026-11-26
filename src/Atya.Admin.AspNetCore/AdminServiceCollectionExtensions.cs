using Atya.Web.HealthChecks;
using Atya.Web.HealthChecks.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Atya.Admin;

/// <summary>
/// Registers the Atya Admin platform services.
/// </summary>
public static class AdminServiceCollectionExtensions
{
    /// <summary>
    /// Adds the Atya Admin platform: the PostgreSQL data source and the standard health checks.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionStringName">The name of the connection string under <c>ConnectionStrings</c>.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddAtyaAdmin(
        this IServiceCollection services,
        string connectionStringName = AdminDatabaseOptions.DefaultConnectionStringName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionStringName);

        services.AddOptions<AdminDatabaseOptions>()
            .Configure<IConfiguration>((options, configuration) =>
                options.ConnectionString ??= configuration.GetConnectionString(connectionStringName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ConnectionString),
                $"Connection string 'ConnectionStrings:{connectionStringName}' is missing. " +
                $"For local development run: dotnet user-secrets set \"ConnectionStrings:{connectionStringName}\" \"<connection string>\"")
            .ValidateOnStart();

        services.AddSingleton(provider =>
        {
            AdminDatabaseOptions options = provider.GetRequiredService<IOptions<AdminDatabaseOptions>>().Value;
            return new NpgsqlDataSourceBuilder(options.ConnectionString).Build();
        });

        services.AddAtyaWebHealthChecks(healthChecks => healthChecks
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: [AtyaHealthCheckTags.Live])
            .AddCheck<PostgresHealthCheck>(PostgresHealthCheck.Name, HealthStatus.Unhealthy, tags: [AtyaHealthCheckTags.Ready]));

        return services;
    }
}
