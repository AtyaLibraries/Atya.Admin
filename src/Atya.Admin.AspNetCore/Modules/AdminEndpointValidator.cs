using System.Text.RegularExpressions;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Modules;

/// <summary>Marks endpoints mapped by the admin platform or its modules.</summary>
internal sealed class AdminEndpointMetadata
{
    public static readonly AdminEndpointMetadata Instance = new();
}

/// <summary>Marks endpoints mapped by a module (inside <c>/api/admin/{moduleId}</c>).</summary>
/// <param name="ModuleId">The module id.</param>
internal sealed record AdminModuleEndpointMetadata(string ModuleId);

/// <summary>
/// ADM0006: finds admin endpoints that share method and route, and host endpoints placed under the admin API prefix.
/// </summary>
internal static partial class AdminEndpointValidator
{
    [GeneratedRegex(@"\{[^}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex RouteParameter();

    public static void Validate(EndpointDataSource endpoints, string apiPrefix, IReadOnlyCollection<string>? declaredPermissions = null)
    {
        var declared = declaredPermissions is null ? null : new HashSet<string>(declaredPermissions, StringComparer.Ordinal);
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

            ValidateAudited(endpoint);

            if (endpoint.Metadata.GetMetadata<AdminModuleEndpointMetadata>() is { } module)
            {
                ValidatePermissions(endpoint, module.ModuleId, declared);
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

    /// <summary>ADM0014: every state-changing admin endpoint records an audit action.</summary>
    private static void ValidateAudited(RouteEndpoint endpoint)
    {
        IEnumerable<string> methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];
        bool changesState = methods.Any(m => !HttpMethods.IsGet(m) && !HttpMethods.IsHead(m) && !HttpMethods.IsOptions(m));

        if (changesState && endpoint.Metadata.GetMetadata<AdminAuditAction>() is null && endpoint.Metadata.GetMetadata<AdminAuditExempt>() is null)
        {
            throw new AdminConfigurationException(
                AdminErrorIds.UnauditedEndpoint,
                $"Endpoint '{endpoint.DisplayName}' changes state but is not audited. Add .Audited(\"{{moduleId}}.<action>\") so every admin write is recorded in the audit log.");
        }
    }

    private static void ValidatePermissions(RouteEndpoint endpoint, string moduleId, HashSet<string>? declared)
    {
        List<string> required = endpoint.Metadata.GetOrderedMetadata<AdminPermissionMetadata>().Select(m => m.Name).ToList();

        if (!required.Any(name => name != AdminPermissions.AdminAccess) && endpoint.Metadata.GetMetadata<AdminSelfServiceMetadata>() is null)
        {
            throw new AdminConfigurationException(
                AdminErrorIds.UnprotectedEndpoint,
                $"Endpoint '{endpoint.DisplayName}' of module '{moduleId}' requires no permission of its own. Add .RequirePermission(\"{moduleId}.<resource>.<action>\") and declare it in Contribute().");
        }

        string? undeclared = declared is null ? null : required.FirstOrDefault(name => !declared.Contains(name));
        if (undeclared is not null)
        {
            throw new AdminConfigurationException(
                AdminErrorIds.UnprotectedEndpoint,
                $"Endpoint '{endpoint.DisplayName}' of module '{moduleId}' requires permission '{undeclared}', which no module declares.");
        }
    }

    private static string Normalize(string pattern)
    {
        string withSlash = pattern.StartsWith('/') ? pattern : "/" + pattern;
        return RouteParameter().Replace(withSlash, "{}").TrimEnd('/').ToLowerInvariant();
    }
}
