using Atya.Admin.Identity;
using Atya.Web.HealthChecks.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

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
    /// Maps the health endpoints, the admin API under <c>/api/admin</c> (authenticated by default)
    /// and the admin UI under <c>/admin</c> with a deep-link fallback to its <c>index.html</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapAtyaAdmin(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapAtyaWebHealthChecks();

        RouteGroupBuilder api = endpoints.MapGroup(ApiPrefix)
            .RequireAuthorization()
            .AddEndpointFilter<AdminRequestHeaderFilter>();
        AuthEndpoints.Map(api);

        // UI files come from the Atya.Admin.Ui static web assets (served by MapStaticAssets in the host).
        endpoints.MapFallbackToFile($"{UiPath}/{{*path:nonfile}}", "admin/index.html");

        return endpoints;
    }
}
