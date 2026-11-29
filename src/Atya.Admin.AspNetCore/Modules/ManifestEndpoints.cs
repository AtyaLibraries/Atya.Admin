using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Modules;

/// <summary>What the admin UI needs to build itself.</summary>
/// <param name="PlatformVersion">Platform version.</param>
/// <param name="Modules">Installed modules.</param>
/// <param name="Navigation">Sidebar items.</param>
public sealed record AdminManifestResponse(
    string PlatformVersion,
    IReadOnlyList<AdminModuleInfo> Modules,
    IReadOnlyList<NavigationItem> Navigation);

internal static class ManifestEndpoints
{
    public static void Map(RouteGroupBuilder api) => api.MapGet("/manifest", Get);

    internal static Ok<AdminManifestResponse> Get(IAdminManifest manifest) =>
        TypedResults.Ok(new AdminManifestResponse(manifest.PlatformVersion, manifest.Modules, manifest.Navigation));
}
