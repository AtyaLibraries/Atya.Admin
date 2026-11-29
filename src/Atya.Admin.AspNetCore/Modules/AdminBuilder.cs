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
        var infos = new List<AdminModuleInfo>(ordered.Count);

        foreach (IAdminModule module in ordered)
        {
            AdminModuleDescriptor descriptor = module.Descriptor;
            module.ConfigureServices(Services);
            module.Contribute(new AdminContributions(descriptor.Id, navigation));
            infos.Add(new AdminModuleInfo(
                descriptor.Id,
                descriptor.DisplayName,
                AdminManifest.VersionOf(module.GetType().Assembly),
                descriptor.Dependencies.Select(d => d.ModuleId).ToList()));
        }

        return new AdminManifest(ordered, infos, AdminModuleGraph.SortNavigation(navigation));
    }
}
