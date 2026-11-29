using Atya.Admin.Modules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Identity;

/// <summary>
/// Runs before the server accepts requests: applies migrations (Development by default)
/// and creates the first administrator when the user table is empty.
/// </summary>
internal sealed partial class AdminStartupService(
    IServiceScopeFactory scopeFactory,
    IOptions<AdminOptions> options,
    IHostEnvironment environment,
    TimeProvider timeProvider,
    ILogger<AdminStartupService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        AdminOptions settings = options.Value;
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();

        // ADM0006: all endpoints are mapped by now; fail before the server accepts requests.
        if (scope.ServiceProvider.GetService<EndpointDataSource>() is { } endpoints)
        {
            AdminEndpointValidator.Validate(endpoints, AdminEndpointRouteBuilderExtensions.ApiPrefix);
        }

        if (settings.Database.ApplyMigrationsOnStartup ?? environment.IsDevelopment())
        {
            AdminIdentityDbContext db = scope.ServiceProvider.GetRequiredService<AdminIdentityDbContext>();
            await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            LogMigrationsApplied(logger, AdminIdentityDbContext.Schema);
        }

        if (!settings.Bootstrap.IsConfigured)
        {
            return;
        }

        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        if (await users.Users.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var admin = new AdminUser
        {
            UserName = settings.Bootstrap.Email,
            Email = settings.Bootstrap.Email,
            EmailConfirmed = true,
            DisplayName = settings.Bootstrap.DisplayName ?? "Administrator",
            CreatedAt = timeProvider.GetUtcNow(),
        };

        IdentityResult result = await users.CreateAsync(admin, settings.Bootstrap.Password!).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            string errors = string.Join("; ", result.Errors.Select(error => error.Description));
            throw new InvalidOperationException($"Could not create the first administrator from 'Admin:Bootstrap': {errors}");
        }

        LogBootstrapAdminCreated(logger, admin.Email!);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied admin database migrations for schema '{Schema}'.")]
    private static partial void LogMigrationsApplied(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Created the first administrator '{Email}' from 'Admin:Bootstrap'. Remove the bootstrap password from configuration.")]
    private static partial void LogBootstrapAdminCreated(ILogger logger, string email);
}
