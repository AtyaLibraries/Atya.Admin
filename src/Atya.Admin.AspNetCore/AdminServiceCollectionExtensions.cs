using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Web.HealthChecks;
using Atya.Web.HealthChecks.Extensions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Atya.Admin;

/// <summary>
/// Registers the Atya Admin platform services.
/// </summary>
public static class AdminServiceCollectionExtensions
{
    /// <summary>The session cookie name.</summary>
    public const string SessionCookieName = ".AtyaAdmin.Session";

    /// <summary>
    /// Adds the Atya Admin platform: PostgreSQL, ASP.NET Core Identity (schema <c>identity</c>),
    /// cookie sign-in and the standard health checks.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Chooses the modules, for example <c>admin =&gt; admin.AddModule&lt;SystemInfoModule&gt;()</c>.</param>
    /// <param name="connectionStringName">The name of the connection string under <c>ConnectionStrings</c>.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="AdminConfigurationException">The module set is invalid (ADM0001–ADM0014).</exception>
    public static IServiceCollection AddAtyaAdmin(
        this IServiceCollection services,
        Action<AdminBuilder>? configure = null,
        string connectionStringName = AdminDatabaseOptions.DefaultConnectionStringName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionStringName);

        var builder = new AdminBuilder(services);
        configure?.Invoke(builder);
        AdminManifest manifest = builder.Build();
        services.AddSingleton(manifest);
        services.AddSingleton<IAdminManifest>(manifest);

        services.TryAddSingleton<IAdminAuditLog, NoOpAdminAuditLog>(); // the Audit module registers the database-backed one first
        services.AddScoped<IAdminAuditContext, AdminAuditContext>();
        services.TryAddSingleton<IAdminSettings, DefaultAdminSettings>(); // the Settings module registers the database-backed one first

        services.AddOptions<AdminOptions>().BindConfiguration(AdminOptions.SectionName);
        AddDatabase(services, connectionStringName);
        AddIdentity(services);

        services.AddProblemDetails();
        services.AddSingleton<PendingMigrationsState>();
        services.AddHostedService<AdminStartupService>();
        services.AddAtyaWebHealthChecks(healthChecks => healthChecks
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: [AtyaHealthCheckTags.Live])
            .AddCheck<PostgresHealthCheck>(PostgresHealthCheck.Name, HealthStatus.Unhealthy, tags: [AtyaHealthCheckTags.Ready])
            .AddCheck<PendingMigrationsHealthCheck>(PendingMigrationsHealthCheck.Name, HealthStatus.Unhealthy, tags: [AtyaHealthCheckTags.Ready]));

        return services;
    }

    private static void AddDatabase(IServiceCollection services, string connectionStringName)
    {
        services.AddOptions<AdminDatabaseOptions>()
            .Configure<IConfiguration>((options, configuration) =>
                options.ConnectionString ??= configuration.GetConnectionString(connectionStringName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ConnectionString),
                $"Connection string 'ConnectionStrings:{connectionStringName}' is missing. " +
                $"For local development run: dotnet user-secrets set \"ConnectionStrings:{connectionStringName}\" \"<connection string>\"")
            .ValidateOnStart();

        services.AddSingleton(provider =>
        {
            AdminDatabaseOptions options = provider.GetRequiredService<IOptions<AdminDatabaseOptions>>().Value;
            return new NpgsqlDataSourceBuilder(options.ConnectionString).Build();
        });

        services.AddDbContext<AdminIdentityDbContext>((provider, options) =>
            AdminIdentityDbContext.Configure(options, provider.GetRequiredService<NpgsqlDataSource>()));
    }

    private static void AddIdentity(IServiceCollection services)
    {
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddAuthorization();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddScoped<IAdminPermissionService, AdminPermissionService>();

        services.AddIdentityCore<AdminUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                // Length over composition rules (NIST SP 800-63B): long passphrases, no forced character classes.
                options.Password.RequiredLength = 12;
                options.Password.RequiredUniqueChars = 4;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireDigit = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireLowercase = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<AdminRole>()
            .AddEntityFrameworkStores<AdminIdentityDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        // Disabling a user or resetting a password changes the security stamp; check it often so other sessions end quickly.
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = SessionCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;

            // The admin UI is a SPA: answer with status codes instead of redirecting to a login page.
            // Replacing Events drops Identity's default handlers, so the security stamp check is wired again here:
            // without it, disabling a user or resetting a password would not end existing sessions.
            options.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync,
                OnRedirectToLogin = context => SetStatus(context.Response, StatusCodes.Status401Unauthorized),
                OnRedirectToAccessDenied = context => SetStatus(context.Response, StatusCodes.Status403Forbidden),
            };
        });
    }

    private static Task SetStatus(HttpResponse response, int statusCode)
    {
        response.StatusCode = statusCode;
        return Task.CompletedTask;
    }
}
