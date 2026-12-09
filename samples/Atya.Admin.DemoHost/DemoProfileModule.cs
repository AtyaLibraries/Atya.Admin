using Atya.Admin.Modules;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.DemoHost;

/// <summary>
/// Declares the demo's custom user profile fields. An app does the same in a module of its own:
/// the Users module stores the values, validates them and shows them on the user page, on My account and in the Users list.
/// </summary>
public sealed class DemoProfileModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "demo";

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "Demo", [new AdminModuleDependency("users")]);

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.ProfileField(new ProfileFieldDefinition(
            "demo.department",
            "Department",
            ProfileFieldType.Choice,
            Options: ["Engineering", "Sales", "Support", "Finance", "Operations"],
            EditableBy: ProfileFieldEditors.Admin,
            ShowInList: true,
            Order: 10));
        contributions.ProfileField(new ProfileFieldDefinition(
            "demo.time-zone",
            "Time zone",
            ProfileFieldType.Text,
            Description: "For example Europe/Berlin",
            MaxLength: 64,
            EditableBy: ProfileFieldEditors.AdminAndUser,
            Order: 20));
        contributions.ProfileField(new ProfileFieldDefinition(
            "demo.start-date",
            "Start date",
            ProfileFieldType.Date,
            EditableBy: ProfileFieldEditors.Admin,
            Order: 30));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
    }
}
