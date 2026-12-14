using Atya.Admin.Authorization;
using Atya.Admin.Data;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Atya.Admin.Identity;

/// <summary>
/// Runs before the server accepts requests: applies migrations (Development by default),
/// prepares the super-admin role and creates the first administrator when the user table is empty.
/// </summary>
internal sealed partial class AdminStartupService(
    IServiceScopeFactory scopeFactory,
    IOptions<AdminOptions> options,
    IHostEnvironment environment,
    PendingMigrationsState pendingMigrations,
    TimeProvider timeProvider,
    AdminKeyCertificate keyCertificate,
    AdminManifest manifest,
    AdminConfigurationWarnings warnings,
    ILogger<AdminStartupService> logger) : IHostedLifecycleService
{
    // StartingAsync runs before every hosted service starts, so the schemas exist before anything reads them;
    // Data Protection loads its key ring from the database in its own hosted service.
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        AdminOptions settings = options.Value;
        _ = keyCertificate.Value; // ADM0023

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;

        bool migrate = settings.Database.ApplyMigrationsOnStartup ?? environment.IsDevelopment();
        bool identityIsNew = false;
        if (migrate)
        {
            AdminIdentityDbContext db = services.GetRequiredService<AdminIdentityDbContext>();
            await AdminMigrations.MigrateAsync(db, cancellationToken).ConfigureAwait(false);
            LogMigrationsApplied(logger, AdminIdentityDbContext.Schema);

            foreach (IAdminModuleDatabase moduleDatabase in services.GetServices<IAdminModuleDatabase>())
            {
                await moduleDatabase.MigrateAsync(cancellationToken).ConfigureAwait(false);
                LogMigrationsApplied(logger, moduleDatabase.Schema);
            }
        }
        else
        {
            identityIsNew = await CheckPendingMigrationsAsync(services, cancellationToken).ConfigureAwait(false);
        }

        CheckConfiguration(settings);

        if (identityIsNew)
        {
            return; // no tables yet; the pending migrations warning says what to do
        }

        try
        {
            await PrepareAccessAsync(services, settings.Bootstrap, cancellationToken).ConfigureAwait(false);
            await CheckBootstrapPasswordAsync(services, settings.Bootstrap, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!migrate && IsDatabaseFailure(exception))
        {
            // Database unreachable or schema not applied yet: health checks report it; requests will fail until fixed.
            LogAccessPreparationFailed(logger, exception);
        }
    }

    private void CheckConfiguration(AdminOptions settings)
    {
        if (!environment.IsProduction())
        {
            return;
        }

        if (settings.DataProtection is { PersistKeysToDatabase: true, HasCertificate: false })
        {
            warnings.Raise(AdminConfigurationWarnings.UnencryptedKeys);
        }

        if (string.IsNullOrWhiteSpace(settings.PublicBaseUrl) && manifest.Modules.Any(module => module.Id == "email"))
        {
            warnings.Raise(AdminConfigurationWarnings.NoPublicBaseUrl);
        }

        if (!settings.Security.RequireTwoFactorForSuperAdmins)
        {
            warnings.Raise(AdminConfigurationWarnings.SuperAdminsWithoutTwoFactor);
        }

        if (settings.Database.ApplyMigrationsOnStartup == true)
        {
            warnings.Raise(AdminConfigurationWarnings.MigrationsOnStartup);
        }
    }

    // After the bootstrap step, so a first start that used the password reports it too.
    private async Task CheckBootstrapPasswordAsync(IServiceProvider services, AdminBootstrapOptions bootstrap, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(bootstrap.Password)
            && await services.GetRequiredService<UserManager<AdminUser>>().Users.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            warnings.Raise(AdminConfigurationWarnings.BootstrapPasswordLeft);
        }
    }

    /// <returns><see langword="true"/> when the identity schema has not been created at all.</returns>
    private async Task<bool> CheckPendingMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var pending = new List<string>();
        bool identityIsNew = false;
        try
        {
            AdminIdentityDbContext db = services.GetRequiredService<AdminIdentityDbContext>();
            identityIsNew = await AdminMigrations.IsNewAsync(db, cancellationToken).ConfigureAwait(false);
            if (identityIsNew || await AdminMigrations.HasPendingAsync(db, cancellationToken).ConfigureAwait(false))
            {
                pending.Add(AdminIdentityDbContext.Schema);
            }

            foreach (IAdminModuleDatabase moduleDatabase in services.GetServices<IAdminModuleDatabase>())
            {
                if (await moduleDatabase.HasPendingMigrationsAsync(cancellationToken).ConfigureAwait(false))
                {
                    pending.Add(moduleDatabase.Schema);
                }
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            // Database unreachable: the postgres health check reports it.
            LogPendingMigrationsCheckFailed(logger, exception);
            return false;
        }

        if (pending.Count > 0)
        {
            pendingMigrations.Set(pending);
            LogPendingMigrations(logger, string.Join(", ", pending));
        }

        return identityIsNew;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task PrepareAccessAsync(IServiceProvider services, AdminBootstrapOptions bootstrap, CancellationToken cancellationToken)
    {
        RoleManager<AdminRole> roles = services.GetRequiredService<RoleManager<AdminRole>>();
        UserManager<AdminUser> users = services.GetRequiredService<UserManager<AdminUser>>();

        if (await roles.FindByNameAsync(AdminPermissions.SuperAdminRole).ConfigureAwait(false) is null)
        {
            Ensure(await roles.CreateAsync(new AdminRole { Name = AdminPermissions.SuperAdminRole }).ConfigureAwait(false), "create the super-admin role");
        }

        bool anyUser = await users.Users.AnyAsync(cancellationToken).ConfigureAwait(false);

        if (!anyUser && bootstrap.IsConfigured)
        {
            var admin = new AdminUser
            {
                UserName = bootstrap.Email,
                Email = bootstrap.Email,
                EmailConfirmed = true,
                DisplayName = bootstrap.DisplayName ?? "Administrator",
                CreatedAt = timeProvider.GetUtcNow(),
            };

            Ensure(await users.CreateAsync(admin, bootstrap.Password!).ConfigureAwait(false), "create the first administrator from 'Admin:Bootstrap'");
            Ensure(await users.AddToRoleAsync(admin, AdminPermissions.SuperAdminRole).ConfigureAwait(false), "make the first administrator a super-admin");
            LogBootstrapAdminCreated(logger, admin.Email!);
            return;
        }

        // Upgrade path for installs created before permissions existed: nobody holds super-admin yet.
        if (anyUser && (await users.GetUsersInRoleAsync(AdminPermissions.SuperAdminRole).ConfigureAwait(false)).Count == 0)
        {
            AdminUser first = await users.Users.OrderBy(u => u.CreatedAt).ThenBy(u => u.Id).FirstAsync(cancellationToken).ConfigureAwait(false);
            Ensure(await users.AddToRoleAsync(first, AdminPermissions.SuperAdminRole).ConfigureAwait(false), "grant super-admin to the first user");
            LogSuperAdminGranted(logger, first.Email ?? first.Id.ToString());
        }
    }

    // EF Core wraps connection failures in InvalidOperationException ("transient failure").
    private static bool IsDatabaseFailure(Exception exception) =>
        exception is NpgsqlException || exception.InnerException is NpgsqlException;

    private static void Ensure(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            string errors = string.Join("; ", result.Errors.Select(error => error.Description));
            throw new InvalidOperationException($"Could not {action}: {errors}");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied admin database migrations for schema '{Schema}'.")]
    private static partial void LogMigrationsApplied(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pending migrations in schemas: {Schemas}. Apply the SQL scripts, or set 'Admin:Database:ApplyMigrationsOnStartup' to true for a one-off. The ready health check reports Unhealthy until then.")]
    private static partial void LogPendingMigrations(ILogger logger, string schemas);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check for pending migrations because the database is not reachable.")]
    private static partial void LogPendingMigrationsCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Created the first administrator '{Email}' from 'Admin:Bootstrap'. Remove the bootstrap password from configuration.")]
    private static partial void LogBootstrapAdminCreated(ILogger logger, string email);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No user held the 'super-admin' role; granted it to the earliest-created user '{User}'.")]
    private static partial void LogSuperAdminGranted(ILogger logger, string user);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not prepare roles in the admin database. Admin access will fail until the database is reachable and migrated.")]
    private static partial void LogAccessPreparationFailed(ILogger logger, Exception exception);
}
