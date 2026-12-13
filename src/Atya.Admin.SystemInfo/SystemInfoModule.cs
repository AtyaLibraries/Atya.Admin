using System.Runtime.InteropServices;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Atya.Admin.SystemInfo;

/// <summary>
/// The "System" page: platform version, runtime and installed modules.
/// Register with <c>admin.AddModule&lt;SystemInfoModule&gt;()</c>.
/// </summary>
public sealed class SystemInfoModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "system";

    /// <summary>View the System page and its API.</summary>
    public const string ReadPermission = "system.info.read";

    /// <summary>Setting: whether the System page shows the environment name.</summary>
    public const string ShowEnvironmentSetting = "system.info.show-environment";

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "System");

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        // No services yet.
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.Permission(new PermissionDefinition(ReadPermission, "View system information"));
        contributions.Setting(new SettingDefinition(
            ShowEnvironmentSetting,
            "Show environment name",
            SettingType.Boolean,
            true,
            Description: "Show the hosting environment (for example Production) on the System page.",
            Group: "System page"));
        contributions.Navigation(new NavigationItem("system.overview", "System", "/system", Icon: "server", Group: "Platform", Order: 100, Permission: ReadPermission));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/info", GetInfo).RequirePermission(ReadPermission);
    }

    internal static async Task<Ok<SystemInfoResponse>> GetInfo(
        IAdminManifest manifest,
        TimeProvider time,
        IHostEnvironment environment,
        IAdminSettings settings,
        IAdminConfigurationWarnings warnings,
        CancellationToken cancellationToken)
    {
        bool showEnvironment = await settings.GetAsync<bool>(ShowEnvironmentSetting, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new SystemInfoResponse(
            manifest.PlatformVersion,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription,
            time.GetUtcNow(),
            manifest.Modules,
            showEnvironment ? environment.EnvironmentName : null,
            warnings.Current));
    }
}

/// <summary>System facts shown on the System page.</summary>
/// <param name="PlatformVersion">Atya.Admin version.</param>
/// <param name="Runtime">.NET runtime description.</param>
/// <param name="OperatingSystem">Operating system description.</param>
/// <param name="ServerTimeUtc">Current server time.</param>
/// <param name="Modules">Installed modules.</param>
/// <param name="Environment">Hosting environment name, or <see langword="null"/> when the <c>system.info.show-environment</c> setting is off.</param>
/// <param name="Warnings">The configuration warnings that apply.</param>
public sealed record SystemInfoResponse(
    string PlatformVersion,
    string Runtime,
    string OperatingSystem,
    DateTimeOffset ServerTimeUtc,
    IReadOnlyList<AdminModuleInfo> Modules,
    string? Environment = null,
    IReadOnlyList<AdminConfigurationWarning>? Warnings = null);
