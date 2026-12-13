using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Atya.Admin;

/// <summary>
/// Security headers and the sign-in rate limit. Wired automatically by <c>AddAtyaAdmin</c> through a startup filter,
/// so a host only calls <c>MapAtyaAdmin()</c>.
/// </summary>
internal static class AdminSecurity
{
    public const string LoginPath = AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/login";

    /// <summary>Every endpoint that signs someone in shares one limit per client address.</summary>
    private static readonly string[] SignInPaths =
    [
        LoginPath,
        LoginPath + "/two-factor",
        AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/passkey/request-options",
        AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/passkey/login",

        // The anonymous email flows (links in emails) share the limit too, so they cannot be used to guess tokens or flood inboxes.
        AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/invitation/check",
        AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/invitation/accept",
        AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/password/forgot",
        AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/password/reset",
        AdminEndpointRouteBuilderExtensions.ApiPrefix + "/auth/email/confirm",
    ];

    public const string TooManyAttempts = "Too many sign-in attempts. Try again in a minute.";

    public static void AddSecurity(IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.AspNetCore.Hosting.IStartupFilter, AdminPipelineStartupFilter>());

        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<AdminOptions>>((options, admin) =>
        {
            AdminLoginRateLimitOptions limit = admin.Value.Security.LoginRateLimit;
            int permitLimit = Math.Max(1, limit.PermitLimit);
            var window = TimeSpan.FromSeconds(Math.Max(1, limit.WindowSeconds));

            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                HttpMethods.IsPost(context.Request.Method) && IsSignIn(context.Request.Path)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = permitLimit, Window = window, QueueLimit = 0, AutoReplenishment = true })
                    : RateLimitPartition.GetNoLimiter("other"));

            options.OnRejected = async (rejected, cancellationToken) =>
            {
                HttpContext http = rejected.HttpContext;
                int retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan span)
                    ? (int)Math.Ceiling(span.TotalSeconds)
                    : (int)window.TotalSeconds;
                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);

                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many requests",
                    Detail = TooManyAttempts,
                };
                await http.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken).ConfigureAwait(false);
            };
        });
    }

    private static bool IsSignIn(PathString path) =>
        SignInPaths.Any(signInPath => path.Equals(signInPath, StringComparison.OrdinalIgnoreCase));

    private static bool IsApiPath(PathString path) =>
        path.StartsWithSegments(AdminEndpointRouteBuilderExtensions.ApiPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the path is under <c>/admin</c> or <c>/api/admin</c>.</summary>
    public static bool IsAdminPath(PathString path) =>
        IsApiPath(path) || path.StartsWithSegments(AdminEndpointRouteBuilderExtensions.UiPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds the headers to responses under <c>/admin</c> and <c>/api/admin</c>.</summary>
    public static Task ApplyHeadersAsync(HttpContext context, RequestDelegate next)
    {
        PathString path = context.Request.Path;
        bool api = IsApiPath(path);
        if (IsAdminPath(path))
        {
            IHeaderDictionary headers = context.Response.Headers;
            headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            if (api)
            {
                headers.CacheControl = "no-store";
            }
        }

        return next(context);
    }
}

/// <summary>
/// Puts the forwarded headers (when enabled), the security headers and the rate limiter at the start of the host's pipeline,
/// and watches for requests that show the server is set up wrongly (ADMW006, ADMW007).
/// </summary>
internal sealed class AdminPipelineStartupFilter(
    IOptions<AdminOptions> options,
    IHostEnvironment environment,
    AdminConfigurationWarnings warnings) : Microsoft.AspNetCore.Hosting.IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            // First, so everything after it (the rate limiter too) sees the client's address and scheme.
            ForwardedHeadersOptions? forwarded = AdminForwardedHeaders.Create(options.Value.ForwardedHeaders);
            if (forwarded is not null)
            {
                app.UseForwardedHeaders(forwarded);
            }

            app.Use(AdminSecurity.ApplyHeadersAsync);
            app.Use(CreateRequestCheck(forwardedHeadersOff: forwarded is null, production: environment.IsProduction()));
            app.UseRateLimiter();
            next(app);
        };

    private Func<HttpContext, RequestDelegate, Task> CreateRequestCheck(bool forwardedHeadersOff, bool production) =>
        (context, next) =>
        {
            bool watchForwarded = forwardedHeadersOff && !warnings.IsRaised(AdminConfigurationWarnings.IgnoredForwardedHeaders);
            bool watchScheme = production && !warnings.IsRaised(AdminConfigurationWarnings.PlainHttp);
            if ((watchForwarded || watchScheme) && AdminSecurity.IsAdminPath(context.Request.Path))
            {
                // Checked when the response starts: a host's own UseForwardedHeaders has run by then.
                context.Response.OnStarting(() =>
                {
                    // The middleware that applies X-Forwarded-For removes it or leaves X-Original-For behind.
                    IHeaderDictionary headers = context.Request.Headers;
                    if (watchForwarded && headers.ContainsKey("X-Forwarded-For") && !headers.ContainsKey("X-Original-For"))
                    {
                        warnings.Raise(AdminConfigurationWarnings.IgnoredForwardedHeaders);
                    }

                    if (watchScheme && !context.Request.IsHttps)
                    {
                        warnings.Raise(AdminConfigurationWarnings.PlainHttp);
                    }

                    return Task.CompletedTask;
                });
            }

            return next(context);
        };
}
