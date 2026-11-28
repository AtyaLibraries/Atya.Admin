using Microsoft.AspNetCore.Http;

namespace Atya.Admin;

/// <summary>
/// Requires <c>X-Atya-Admin: 1</c> on state-changing admin API requests.
/// Browsers cannot add custom headers to cross-site form posts, so together with the
/// SameSite=Strict session cookie this blocks cross-site request forgery.
/// </summary>
internal sealed class AdminRequestHeaderFilter : IEndpointFilter
{
    public const string HeaderName = "X-Atya-Admin";

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpRequest request = context.HttpContext.Request;
        bool isSafe = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);

        if (!isSafe && request.Headers[HeaderName] != "1")
        {
            return ValueTask.FromResult<object?>(TypedResults.Problem(
                title: "Missing admin request header",
                detail: $"State-changing admin requests must send the '{HeaderName}: 1' header.",
                statusCode: StatusCodes.Status400BadRequest));
        }

        return next(context);
    }
}
