using Atya.Admin;
using Atya.Admin.Access;
using Atya.Admin.Audit;
using Atya.Admin.DemoHost;
using Atya.Admin.Email;
using Atya.Admin.Settings;
using Atya.Admin.SystemInfo;
using Atya.Admin.Users;
using Microsoft.Extensions.Diagnostics.HealthChecks;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddAtyaAdmin(admin => admin
    .AddModule<SystemInfoModule>()
    .AddModule<UsersModule>()
    .AddModule<AccessModule>()
    .AddModule<SettingsModule>()
    .AddModule<AuditModule>()
    .AddModule<EmailModule>()
    .AddModule<DemoProfileModule>()
    .AddModule<DemoProductsModule>());

WebApplication app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapAtyaAdmin();

// Development-only status page; it reveals the database server version, so it is never mapped elsewhere.
if (app.Environment.IsDevelopment())
{
    app.MapGet("/", async (HealthCheckService health, CancellationToken cancellationToken) =>
    {
        HealthReport report = await health.CheckHealthAsync(r => r.Name == "postgres", cancellationToken);
        HealthReportEntry postgres = report.Entries["postgres"];

        string status = postgres.Status == HealthStatus.Healthy
            ? $"connected (PostgreSQL {postgres.Data["serverVersion"]})"
            : $"NOT reachable: {postgres.Exception?.Message ?? postgres.Description}";

        return Results.Text($"Atya.Admin demo host{Environment.NewLine}Postgres: {status}{Environment.NewLine}Admin UI: /admin{Environment.NewLine}");
    });
}

await app.RunAtyaAdminAsync();

/// <summary>Entry point, public so integration tests can host the app.</summary>
public partial class Program;
