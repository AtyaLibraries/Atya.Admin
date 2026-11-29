using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Modules;

/// <summary>Marks endpoints mapped by the admin platform or its modules.</summary>
internal sealed class AdminEndpointMetadata
{
    public static readonly AdminEndpointMetadata Instance = new();
}

/// <summary>
/// ADM0006: finds admin endpoints that share method and route, and host endpoints placed under the admin API prefix.
/// </summary>
internal static partial class AdminEndpointValidator
{
    [GeneratedRegex(@"\{[^}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex RouteParameter();

    public static void Validate(EndpointDataSource endpoints, string apiPrefix)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (RouteEndpoint endpoint in endpoints.Endpoints.OfType<RouteEndpoint>())
        {
            string pattern = Normalize(endpoint.RoutePattern.RawText ?? string.Empty);
            if (!pattern.StartsWith(apiPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (endpoint.Metadata.GetMetadata<AdminEndpointMetadata>() is null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.RouteConflict,
                    $"Endpoint '{endpoint.DisplayName}' is mapped under '{apiPrefix}', which is reserved for the admin platform. Map it in a module or move it.");
            }

            IEnumerable<string> methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];
            foreach (string method in methods)
            {
                string key = $"{method} {pattern}";
                if (!seen.TryAdd(key, endpoint.DisplayName ?? key))
                {
                    throw new AdminConfigurationException(
                        AdminErrorIds.RouteConflict,
                        $"Two admin endpoints handle {key}: '{seen[key]}' and '{endpoint.DisplayName}'.");
                }
            }
        }
    }

    private static string Normalize(string pattern)
    {
        string withSlash = pattern.StartsWith('/') ? pattern : "/" + pattern;
        return RouteParameter().Replace(withSlash, "{}").TrimEnd('/').ToLowerInvariant();
    }
}
