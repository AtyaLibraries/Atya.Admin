using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Data;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Web.HealthChecks;
using Atya.Web.HealthChecks.Extensions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
    /// <exception cref="AdminConfigurationException">The module set is invalid (ADM0001–ADM0022).</exception>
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
        services.TryAddSingleton<Atya.Admin.Email.IAdminEmailSender, Atya.Admin.Email.NoOpAdminEmailSender>(); // the Email module registers the real one first
        services.TryAddSingleton<IAdminSettings, DefaultAdminSettings>(); // the Settings module registers the database-backed one first

        // Client routes may contain dots (template keys); see AdminUiRouteConstraint.
        services.Configure<Microsoft.AspNetCore.Routing.RouteOptions>(options => options.SetParameterPolicy<AdminUiRouteConstraint>(AdminUiRouteConstraint.Name));

        services.AddOptions<AdminOptions>()
            .BindConfiguration(AdminOptions.SectionName)
            .Validate(
                options => string.IsNullOrWhiteSpace(options.PublicBaseUrl) || AdminLinks.TryNormalize(options.PublicBaseUrl, out _),
                "'Admin:PublicBaseUrl' must be an absolute http or https URL, for example https://admin.example.com.")
            .ValidateOnStart();
        services.AddHttpContextAccessor();
        services.AddSingleton<IAdminLinks, AdminLinks>();
        services.AddScoped<IAdminUsers, AdminUsers>();
        services.AddSingleton<Email.AdminVerificationThrottle>();
        services.AddScoped<Email.IAdminAccountEmails, Email.AdminAccountEmails>();
        services.AddScoped<AdminSignInNotifier>();
        services.AddScoped<AdminSessionStore>();
        services.AddHostedService<AdminSessionRetentionService>();
        AddDatabase(services, connectionStringName);
        AddIdentity(services);
        AdminDataProtection.Add(services);

        services.AddProblemDetails();
        AdminSecurity.AddSecurity(services);
        services.AddSingleton<PendingMigrationsState>();
        services.AddSingleton<AdminConfigurationWarnings>();
        services.AddSingleton<IAdminConfigurationWarnings>(provider => provider.GetRequiredService<AdminConfigurationWarnings>());
        services.AddHostedService<AdminStartupService>();

        // ADM0006, ADM0009, ADM0014, ADM0022: checked when the pipeline is built, when all endpoints exist.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.AspNetCore.Hosting.IStartupFilter, AdminEndpointStartupFilter>());
        services.AddAtyaWebHealthChecks(healthChecks => healthChecks
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: [AtyaHealthCheckTags.Live])
            .AddCheck<PostgresHealthCheck>(PostgresHealthCheck.Name, HealthStatus.Unhealthy, tags: [AtyaHealthCheckTags.Ready])
            .AddCheck<PendingMigrationsHealthCheck>(PendingMigrationsHealthCheck.Name, HealthStatus.Unhealthy, tags: [AtyaHealthCheckTags.Ready])
            .AddCheck<AdminConfigurationHealthCheck>(AdminConfigurationHealthCheck.Name, HealthStatus.Degraded, tags: [AtyaHealthCheckTags.Ready]));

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

        services.AddSingleton<AdminOfflineState>();
        services.AddSingleton(provider => new NpgsqlDataSourceBuilder(ConnectionString(provider)).Build());

        services.AddDbContext<AdminIdentityDbContext>((provider, options) =>
            AdminIdentityDbContext.Configure(options, provider.GetRequiredService<NpgsqlDataSource>()));
    }

    // Writing the SQL scripts and "dotnet ef migrations add" never connect, so they work without a connection string.
    private static string? ConnectionString(IServiceProvider provider)
    {
        const string Offline = "Host=offline;Database=offline";
        if (provider.GetRequiredService<AdminOfflineState>().IsOffline)
        {
            return Offline;
        }

        try
        {
            return provider.GetRequiredService<IOptions<AdminDatabaseOptions>>().Value.ConnectionString;
        }
        catch (OptionsValidationException) when (EF.IsDesignTime)
        {
            return Offline;
        }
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

                // Invitation, password reset and email confirmation links each have their own token provider, so their lifetimes differ.
                options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.Name;
                options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProvider.Name;

                // Schema version 3 adds the passkey table (migration AddPasskeys).
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
            })
            .AddRoles<AdminRole>()
            .AddPasswordValidator<AdminPasswordValidator>()
            .AddEntityFrameworkStores<AdminIdentityDbContext>()
            .AddSignInManager<AdminSignInManager>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<InvitationTokenProvider>(InvitationTokenProvider.Name)
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.Name)
            .AddTokenProvider<EmailConfirmationTokenProvider>(EmailConfirmationTokenProvider.Name);

        // The framework's passkey handler, with the relying party's display name set to "Atya Admin".
        services.AddScoped<IPasskeyHandler<AdminUser>>(provider => new AdminPasskeyHandler(new PasskeyHandler<AdminUser>(
            provider.GetRequiredService<UserManager<AdminUser>>(),
            provider.GetRequiredService<IOptions<IdentityPasskeyOptions>>())));

        // Passkeys: the relying party is the request host unless Admin:Security:Passkeys:ServerName says otherwise.
        // User verification is required, so a passkey sign-in is a full second factor on its own.
        services.AddOptions<IdentityPasskeyOptions>().Configure<IOptions<AdminOptions>>((options, admin) =>
        {
            options.ServerDomain = string.IsNullOrWhiteSpace(admin.Value.Security.Passkeys.ServerName) ? null : admin.Value.Security.Passkeys.ServerName.Trim();
            options.UserVerificationRequirement = "required";
        });

        // Disabling a user or resetting a password changes the security stamp; check it often so other sessions end quickly.
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.FromMinutes(1);

            // The refreshed principal is built from the database; carry the sign-in time over so the absolute lifetime keeps counting.
            options.OnRefreshingPrincipal = context =>
            {
                ClaimsIdentity? identity = context.NewPrincipal?.Identities.FirstOrDefault();
                foreach (Claim claim in AdminSession.KeptClaims(context.CurrentPrincipal))
                {
                    if (identity is not null && !identity.HasClaim(c => c.Type == claim.Type))
                    {
                        identity.AddClaim(claim);
                    }
                }

                return Task.CompletedTask;
            };
        });

        // Cookie expiry (and the sign-in time stored in it) follows the host's TimeProvider, so tests can move time.
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<TimeProvider, IOptions<AdminOptions>>((options, time, admin) =>
            {
                options.TimeProvider = time;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(Math.Max(1, admin.Value.Security.IdleTimeoutMinutes));
            });

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = SessionCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.SlidingExpiration = true;

            // The admin UI is a SPA: answer with status codes instead of redirecting to a login page.
            // Replacing Events drops Identity's default handlers, so the security stamp check is wired again here:
            // without it, disabling a user or resetting a password would not end existing sessions.
            options.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = ValidateSessionAsync,
                OnRedirectToLogin = context => SetStatus(context.Response, StatusCodes.Status401Unauthorized),
                OnRedirectToAccessDenied = context => SetStatus(context.Response, StatusCodes.Status403Forbidden),
            };
        });
    }

    /// <summary>The security stamp check, then the absolute session lifetime.</summary>
    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        await SecurityStampValidator.ValidatePrincipalAsync(context).ConfigureAwait(false);
        if (context.Principal is null)
        {
            return; // the stamp check already rejected the session
        }

        IServiceProvider services = context.HttpContext.RequestServices;
        TimeSpan lifetime = TimeSpan.FromHours(Math.Max(1, services.GetRequiredService<IOptions<AdminOptions>>().Value.Security.AbsoluteSessionHours));
        bool expired = !AdminSession.TryGetSignedInAt(context.Principal, out DateTimeOffset signedInAt)
            || services.GetRequiredService<TimeProvider>().GetUtcNow() - signedInAt >= lifetime;

        // The session record decides whether this particular sign-in is still allowed (ended, expired, or a cookie from before records existed).
        bool recordOk = !expired
            && AdminSessionStore.GetSessionId(context.Principal) is { } sessionId
            && Guid.TryParse(context.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out Guid userId)
            && await services.GetRequiredService<AdminSessionStore>().ValidateAndTouchAsync(sessionId, userId, context.HttpContext.RequestAborted).ConfigureAwait(false);

        if (!recordOk)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        }
    }

    private static Task SetStatus(HttpResponse response, int statusCode)
    {
        response.StatusCode = statusCode;
        return Task.CompletedTask;
    }
}
