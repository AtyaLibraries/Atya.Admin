using System.Text.RegularExpressions;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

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
/// Runs <see cref="AdminEndpointValidator"/> once the request pipeline is built, before the server accepts requests.
/// A hosted service runs too early: <c>WebApplication</c> publishes its endpoints only when the pipeline is built.
/// </summary>
internal sealed class AdminEndpointStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);

        if (app.ApplicationServices.GetService<EndpointDataSource>() is { } endpoints)
        {
            IAdminManifest manifest = app.ApplicationServices.GetRequiredService<IAdminManifest>();
            AdminEndpointValidator.Validate(
                endpoints,
                AdminEndpointRouteBuilderExtensions.ApiPrefix,
                manifest.Permissions.Select(p => p.Name).ToList(),
                manifest.Pages);
        }
    };
}

/// <summary>
/// ADM0006, ADM0009, ADM0014 and ADM0022: finds admin endpoints that share method and route, and host endpoints placed under the admin API prefix.
/// </summary>
internal static partial class AdminEndpointValidator
{
    [GeneratedRegex(@"\{[^}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex RouteParameter();

    public static void Validate(
        EndpointDataSource endpoints,
        string apiPrefix,
        IReadOnlyCollection<string>? declaredPermissions = null,
        IReadOnlyList<AdminPageInfo>? pages = null)
    {
        var moduleEndpoints = new HashSet<(string ModuleId, string Method, string Pattern)>();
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
                foreach (string method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                {
                    moduleEndpoints.Add((module.ModuleId, method.ToUpperInvariant(), pattern));
                }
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

        ValidatePageEndpoints(apiPrefix, pages ?? [], moduleEndpoints);
    }

    /// <summary>ADM0022: every endpoint a page uses is mapped by the page's own module with that method.</summary>
    private static void ValidatePageEndpoints(
        string apiPrefix,
        IReadOnlyList<AdminPageInfo> pages,
        HashSet<(string ModuleId, string Method, string Pattern)> moduleEndpoints)
    {
        foreach ((string moduleId, AdminPageDefinition page) in pages)
        {
            foreach ((string method, string endpoint) in PagePaths.Endpoints(page))
            {
                string pattern = Normalize(apiPrefix + PagePaths.ApiPath(moduleId, endpoint));
                if (!moduleEndpoints.Contains((moduleId, method, pattern)) && !moduleEndpoints.Contains((moduleId, "*", pattern)))
                {
                    throw new AdminConfigurationException(
                        AdminErrorIds.UnknownPageEndpoint,
                        $"Page '{page.Id}' uses {method} '{endpoint}', but module '{moduleId}' maps no such endpoint. Map it in MapEndpoints or fix the page.");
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
