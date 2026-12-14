using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Web.HealthChecks.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin;

/// <summary>
/// Maps the Atya Admin platform endpoints.
/// </summary>
public static class AdminEndpointRouteBuilderExtensions
{
    /// <summary>The admin API prefix.</summary>
    public const string ApiPrefix = "/api/admin";

    /// <summary>The admin UI path.</summary>
    public const string UiPath = "/admin";

    /// <summary>
    /// Maps the health endpoints, the admin API under <c>/api/admin</c> (authenticated by default),
    /// one route group per module (<c>/api/admin/{moduleId}</c>) and the admin UI under <c>/admin</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapAtyaAdmin(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapAtyaWebHealthChecks();

        RouteGroupBuilder api = endpoints.MapGroup(ApiPrefix)
            .RequireAuthorization()
            .AddEndpointFilter<AdminRequestHeaderFilter>()
            .AddEndpointFilter<AdminAuditFilter>()
            .WithMetadata(AdminEndpointMetadata.Instance);

        // Sign-in/out and the session work for any signed-in user; everything else needs admin.access.
        AuthEndpoints.Map(api);
        AccountEndpoints.Map(api);
        UserLookupEndpoints.Map(api);
        ManifestEndpoints.Map(api).RequirePermission(AdminPermissions.AdminAccess);

        AdminManifest manifest = endpoints.ServiceProvider.GetRequiredService<AdminManifest>();
        foreach (IAdminModule module in manifest.ModuleInstances)
        {
            RouteGroupBuilder group = api.MapGroup("/" + module.Descriptor.Id)
                .RequirePermission(AdminPermissions.AdminAccess)
                .WithMetadata(new AdminModuleEndpointMetadata(module.Descriptor.Id));
            module.MapEndpoints(group);
        }

        // UI files come from the Atya.Admin.Ui static web assets (served by MapStaticAssets in the host).
        endpoints.MapFallbackToFile($"{UiPath}/{{*path:{AdminUiRouteConstraint.Name}}}", "admin/index.html");

        return endpoints;
    }
}
