using System.Net;
using Atya.Admin.Modules;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static HelpDesk.Tests.Api;

namespace HelpDesk.Tests;

public sealed class StartupTests(HelpDeskApp app)
{
    [Fact]
    public async Task The_app_starts_and_is_ready()
    {
        using HttpClient client = app.Factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancel);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Development_creates_the_helpdesk_schema()
    {
        _ = app.Factory.Services;
        await using NpgsqlConnection connection = new(app.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using NpgsqlCommand command = new(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'helpdesk' ORDER BY table_name", connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Cancel);
        List<string> tables = [];
        while (await reader.ReadAsync(Cancel))
        {
            tables.Add(reader.GetString(0));
        }

        Assert.Equal(["__ef_migrations_history", "comments", "tickets"], tables);
    }

    [Fact]
    public async Task The_manifest_lists_the_five_pages()
    {
        using HttpClient admin = await app.SignInAsAdminAsync();
        var manifest = await admin.GetJsonAsync("/api/admin/manifest");
        string[] pages =
        [
            .. manifest.GetProperty("pages").EnumerateArray()
                .Where(p => p.GetProperty("moduleId").GetString() == "helpdesk")
                .Select(p => p.GetProperty("route").GetString()!)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(["/tickets", "/tickets/new", "/tickets/{id}", "/tickets/{id}/comments/new", "/tickets/{id}/edit"], pages);
    }

    [Fact]
    public void The_module_declares_its_setting_profile_field_and_email()
    {
        IAdminManifest manifest = app.Factory.Services.GetRequiredService<IAdminManifest>();

        Assert.Contains(manifest.Settings, s => s.Definition.Key == "helpdesk.sla.hours");
        Assert.Contains(manifest.ProfileFields, f => f.Definition.Key == "helpdesk.team");
        Assert.Contains(manifest.EmailTemplates, t => t.Definition.Key == "helpdesk.ticket-assigned");
    }
}
