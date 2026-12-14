using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Atya.Admin;

/// <summary>
/// Builds absolute URLs of admin UI pages, for emails and other messages. The base is <c>Admin:PublicBaseUrl</c>,
/// otherwise the scheme and host of the current request; the platform's own emails use the same rule.
/// </summary>
public interface IAdminLinks
{
    /// <summary>The absolute URL of an admin UI page.</summary>
    /// <param name="route">
    /// The page's route with the values filled in, starting with <c>/</c>, for example <c>$"/tickets/{ticket.Id}"</c>.
    /// It may have a query string. Escape values that are not ids or numbers with <see cref="Uri.EscapeDataString(string)"/>.
    /// </param>
    /// <returns>For example <c>https://admin.example.com/admin/tickets/42</c>.</returns>
    /// <exception cref="ArgumentException">The route does not start with <c>/</c> or still has a <c>{placeholder}</c>.</exception>
    /// <exception cref="InvalidOperationException">There is no request and <c>Admin:PublicBaseUrl</c> is not set.</exception>
    string Page(string route);
}

internal sealed class AdminLinks(IOptions<AdminOptions> options, IHttpContextAccessor httpContext) : IAdminLinks
{
    public string Page(string route)
    {
        ArgumentException.ThrowIfNullOrEmpty(route);
        if (route[0] != '/' || route.Contains('{', StringComparison.Ordinal))
        {
            throw new ArgumentException($"'{route}' is not an admin page. Start with '/' and fill in every {{placeholder}}.", nameof(route));
        }

        return BaseUrl() + AdminEndpointRouteBuilderExtensions.UiPath + route;
    }

    private string BaseUrl()
    {
        if (TryNormalize(options.Value.PublicBaseUrl, out string configured))
        {
            return configured;
        }

        HttpRequest request = httpContext.HttpContext?.Request
            ?? throw new InvalidOperationException("Set 'Admin:PublicBaseUrl' to build links outside a request.");
        return $"{request.Scheme}://{request.Host}";
    }

    /// <summary>True when <paramref name="value"/> is an absolute http or https URL; <paramref name="normalized"/> is its origin and path without a trailing slash.</summary>
    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return false;
        }

        normalized = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return true;
    }
}
