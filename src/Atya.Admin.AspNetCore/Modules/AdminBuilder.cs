using Atya.Admin.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Modules;

/// <summary>
/// Chooses which modules the admin platform runs. Passed to <c>AddAtyaAdmin(admin =&gt; ...)</c>.
/// </summary>
public sealed class AdminBuilder
{
    private readonly List<IAdminModule> modules = [];

    internal AdminBuilder(IServiceCollection services) => Services = services;

    /// <summary>Gets the application service collection.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Registers a module.</summary>
    /// <typeparam name="TModule">The module type.</typeparam>
    /// <returns>The same builder.</returns>
    public AdminBuilder AddModule<TModule>()
        where TModule : IAdminModule, new() => AddModule(new TModule());

    /// <summary>Registers a module instance.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The same builder.</returns>
    public AdminBuilder AddModule(IAdminModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        modules.Add(module);
        return this;
    }

    /// <summary>
    /// Validates the modules, lets each register services and contributions (dependencies first)
    /// and returns the frozen manifest.
    /// </summary>
    internal AdminManifest Build()
    {
        IReadOnlyList<IAdminModule> ordered = AdminModuleGraph.Order(modules);
        var navigation = new List<ModuleNavigationItem>();
        var permissions = AdminPermissions.Platform.Select(p => new ModulePermission(AdminModuleGraph.PlatformId, p)).ToList();
        var settings = new List<AdminSettingInfo>();
        var emailTemplates = Atya.Admin.Email.AdminEmailTemplates.Platform.Select(t => new Atya.Admin.Email.AdminEmailTemplateInfo(null, t)).ToList();
        var profileFields = new List<AdminProfileFieldInfo>();
        var pages = new List<AdminPageInfo>();
        var infos = new List<AdminModuleInfo>(ordered.Count);

        foreach (IAdminModule module in ordered)
        {
            AdminModuleDescriptor descriptor = module.Descriptor;
            module.ConfigureServices(Services);
            module.Contribute(new AdminContributions(descriptor.Id, navigation, permissions, settings, emailTemplates, profileFields, pages));
            infos.Add(new AdminModuleInfo(
                descriptor.Id,
                descriptor.DisplayName,
                AdminManifest.VersionOf(module.GetType().Assembly),
                descriptor.Dependencies.Select(d => d.ModuleId).ToList()));
        }

        IReadOnlyList<PermissionDefinition> declared = AdminModuleGraph.ValidatePermissions(permissions);
        IReadOnlyList<NavigationItem> sortedNavigation = AdminModuleGraph.SortNavigation(navigation);
        AdminModuleGraph.ValidateNavigationPermissions(sortedNavigation, declared);
        AdminModuleGraph.ValidateSettings(settings, declared);
        AdminModuleGraph.ValidateEmailTemplates(emailTemplates);
        AdminModuleGraph.ValidateProfileFields(profileFields, ordered.Any(m => m.Descriptor.Id == "users"));
        AdminModuleGraph.ValidatePages(pages, declared);

        return new AdminManifest(ordered, infos, sortedNavigation, declared, settings, emailTemplates, profileFields, pages);
    }
}
