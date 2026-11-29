using System.Runtime.InteropServices;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.SystemInfo;

/// <summary>
/// The "System" page: platform version, runtime and installed modules.
/// Register with <c>admin.AddModule&lt;SystemInfoModule&gt;()</c>.
/// </summary>
public sealed class SystemInfoModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "system";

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
        contributions.Navigation(new NavigationItem("system.overview", "System", "/system", Icon: "server", Group: "Platform", Order: 100));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/info", GetInfo);
    }

    internal static Ok<SystemInfoResponse> GetInfo(IAdminManifest manifest, TimeProvider time) =>
        TypedResults.Ok(new SystemInfoResponse(
            manifest.PlatformVersion,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription,
            time.GetUtcNow(),
            manifest.Modules));
}

/// <summary>System facts shown on the System page.</summary>
/// <param name="PlatformVersion">Atya.Admin version.</param>
/// <param name="Runtime">.NET runtime description.</param>
/// <param name="OperatingSystem">Operating system description.</param>
/// <param name="ServerTimeUtc">Current server time.</param>
/// <param name="Modules">Installed modules.</param>
public sealed record SystemInfoResponse(
    string PlatformVersion,
    string Runtime,
    string OperatingSystem,
    DateTimeOffset ServerTimeUtc,
    IReadOnlyList<AdminModuleInfo> Modules);
