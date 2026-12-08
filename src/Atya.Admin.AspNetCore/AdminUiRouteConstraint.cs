using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin;

/// <summary>
/// Matches admin UI client routes for the index.html fallback. Unlike the built-in <c>nonfile</c> constraint it accepts
/// dots in route values (for example <c>/admin/email/templates/admin.invitation</c>) and only rejects paths that look
/// like static assets, so a missing asset still returns 404 instead of the app.
/// </summary>
internal sealed class AdminUiRouteConstraint : IRouteConstraint
{
    public const string Name = "atyaadminui";

    private static readonly HashSet<string> AssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".mjs", ".css", ".map", ".json", ".txt", ".xml", ".webmanifest",
        ".woff", ".woff2", ".ttf", ".otf", ".eot",
        ".png", ".jpg", ".jpeg", ".gif", ".svg", ".ico", ".webp", ".avif",
    };

    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection)
    {
        ArgumentNullException.ThrowIfNull(values);
        string path = values.TryGetValue(routeKey, out object? value) ? value?.ToString() ?? string.Empty : string.Empty;
        return IsClientRoute(path);
    }

    internal static bool IsClientRoute(string path)
    {
        if (path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string lastSegment = path[(path.LastIndexOf('/') + 1)..];
        return !AssetExtensions.Contains(Path.GetExtension(lastSegment));
    }
}
