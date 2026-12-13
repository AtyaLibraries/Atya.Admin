using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atya.Admin.Settings;

/// <summary>
/// The "Settings" page and API: typed settings that modules declare with <c>contributions.Setting(...)</c>, with change history.
/// Owns the PostgreSQL schema <c>settings</c>. Register with <c>admin.AddModule&lt;SettingsModule&gt;()</c>;
/// it replaces the platform's default <see cref="IAdminSettings"/> with the database-backed one.
/// </summary>
public sealed class SettingsModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "settings";

    /// <summary>View settings.</summary>
    public const string ReadPermission = "settings.read";

    /// <summary>Change settings.</summary>
    public const string WritePermission = "settings.write";

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "Settings");

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<AdminOptions>()
            .Validate(admin => admin.CacheRefreshSeconds >= 0, "Admin:CacheRefreshSeconds must be 0 or more.");
        services.AddDbContext<SettingsDbContext>((provider, options) =>
            AdminDatabase.Configure(options, provider, SettingsDbContext.Schema));
        services.AddSingleton<IAdminModuleDatabase, SettingsModuleDatabase>();
        services.AddSingleton<DatabaseAdminSettings>();
        services.Replace(ServiceDescriptor.Singleton<IAdminSettings>(provider => provider.GetRequiredService<DatabaseAdminSettings>()));
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.Permission(new PermissionDefinition(ReadPermission, "View settings"));
        contributions.Permission(new PermissionDefinition(WritePermission, "Change settings", IsDangerous: true));
        contributions.Navigation(new NavigationItem("settings.list", "Settings", "/settings", Icon: "settings", Group: "Platform", Order: 50, Permission: ReadPermission));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/", SettingEndpoints.ListAsync).RequirePermission(ReadPermission);
        group.MapGet("/{key}", SettingEndpoints.GetAsync).RequirePermission(ReadPermission);
        group.MapPut("/{key}", SettingEndpoints.SaveAsync).RequirePermission(WritePermission).Audited("settings.update");
        group.MapPost("/{key}/reset", SettingEndpoints.ResetAsync).RequirePermission(WritePermission).Audited("settings.reset");
        group.MapGet("/{key}/history", SettingEndpoints.HistoryAsync).RequirePermission(ReadPermission);
    }
}
