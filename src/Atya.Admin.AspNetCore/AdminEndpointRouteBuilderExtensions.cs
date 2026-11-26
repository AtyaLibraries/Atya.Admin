using Atya.Web.HealthChecks.Extensions;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin;

/// <summary>
/// Maps the Atya Admin platform endpoints.
/// </summary>
public static class AdminEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the Atya Admin endpoints. Currently: <c>/health</c>, <c>/health/live</c> and <c>/health/ready</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapAtyaAdmin(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapAtyaWebHealthChecks();

        return endpoints;
    }
}
