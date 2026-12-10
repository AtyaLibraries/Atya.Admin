using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atya.Admin.Audit;

/// <summary>
/// The "Audit log" page and API: an append-only record of every admin write (who, what, to whom, when, from where, result).
/// Owns the PostgreSQL schema <c>audit</c>. Register with <c>admin.AddModule&lt;AuditModule&gt;()</c>;
/// it replaces the platform's no-op <see cref="IAdminAuditLog"/> with the database-backed one.
/// </summary>
public sealed class AuditModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "audit";

    /// <summary>View the audit log.</summary>
    public const string ReadPermission = "audit.read";

    /// <summary>Setting: how many days entries are kept.</summary>
    public const string RetentionDaysSetting = "audit.retention.days";

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "Audit");

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddDbContext<AuditDbContext>((provider, options) =>
            AdminDatabase.Configure(options, provider, AuditDbContext.Schema));
        services.AddSingleton<IAdminModuleDatabase, AuditModuleDatabase>();
        services.Replace(ServiceDescriptor.Singleton<IAdminAuditLog, DatabaseAdminAuditLog>());
        services.AddHostedService<AuditRetentionService>();
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.Permission(new PermissionDefinition(ReadPermission, "View the audit log"));
        contributions.Setting(new SettingDefinition(
            RetentionDaysSetting,
            "Keep entries for (days)",
            SettingType.Integer,
            365L,
            Description: "Audit entries older than this are deleted once a day.",
            Group: "Retention",
            Min: 7,
            Max: 3650));
        contributions.Navigation(new NavigationItem("audit.log", "Audit log", "/audit", Icon: "scroll-text", Group: "Platform", Order: 60, Permission: ReadPermission));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/", AuditEndpoints.ListAsync).RequirePermission(ReadPermission);
        group.MapGet("/sign-ins", SignInReport.GetAsync).RequirePermission(ReadPermission);
        group.MapGet("/actions", AuditEndpoints.Actions).RequirePermission(ReadPermission);
        group.MapGet("/{id:long}", AuditEndpoints.GetAsync).RequirePermission(ReadPermission);
    }
}
