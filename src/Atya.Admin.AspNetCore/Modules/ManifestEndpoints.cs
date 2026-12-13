using System.Security.Claims;
using Atya.Admin.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Modules;

/// <summary>What the admin UI needs to build itself.</summary>
/// <param name="PlatformVersion">Platform version.</param>
/// <param name="Modules">Installed modules.</param>
/// <param name="Navigation">Sidebar items the current user may see.</param>
/// <param name="Permissions">Every declared permission.</param>
/// <param name="Pages">Every declared page; the UI shows "No access" for pages the user may not open.</param>
public sealed record AdminManifestResponse(
    string PlatformVersion,
    IReadOnlyList<AdminModuleInfo> Modules,
    IReadOnlyList<NavigationItem> Navigation,
    IReadOnlyList<PermissionDefinition> Permissions,
    IReadOnlyList<AdminPageResponse> Pages);

internal static class ManifestEndpoints
{
    public static RouteHandlerBuilder Map(RouteGroupBuilder api) => api.MapGet("/manifest", GetAsync);

    internal static async Task<Ok<AdminManifestResponse>> GetAsync(IAdminManifest manifest, IAdminPermissionService permissions, ClaimsPrincipal user)
    {
        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(user).ConfigureAwait(false);
        List<NavigationItem> visible = manifest.Navigation.Where(item => item.Permission is null || granted.Contains(item.Permission)).ToList();
        return TypedResults.Ok(new AdminManifestResponse(manifest.PlatformVersion, manifest.Modules, visible, manifest.Permissions, manifest.Pages.Select(PagePaths.ToResponse).ToList()));
    }
}
