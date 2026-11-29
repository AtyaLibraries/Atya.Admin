using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Modules;

/// <summary>
/// A feature module of the admin platform. Modules are registered explicitly with
/// <c>AddAtyaAdmin(admin =&gt; admin.AddModule&lt;TModule&gt;())</c>; nothing is discovered by scanning.
/// </summary>
public interface IAdminModule
{
    /// <summary>Gets the module identity and dependencies.</summary>
    AdminModuleDescriptor Descriptor { get; }

    /// <summary>Registers the module's services. Called once at startup, dependencies first.</summary>
    /// <param name="services">The application service collection.</param>
    void ConfigureServices(IServiceCollection services);

    /// <summary>Declares what the module adds to the admin (navigation, later permissions and settings).</summary>
    /// <param name="contributions">The contribution collector.</param>
    void Contribute(IAdminContributions contributions);

    /// <summary>
    /// Maps the module's API. <paramref name="group"/> is already scoped to <c>/api/admin/{moduleId}</c>
    /// and requires a signed-in administrator.
    /// </summary>
    /// <param name="group">The module's route group.</param>
    void MapEndpoints(RouteGroupBuilder group);
}

/// <summary>
/// Identity of a module.
/// </summary>
/// <param name="Id">Unique kebab-case id, for example <c>users</c> or <c>order-history</c>. Also the API path segment.</param>
/// <param name="DisplayName">Name shown in the admin UI.</param>
/// <param name="Dependencies">Modules that must also be registered.</param>
public sealed record AdminModuleDescriptor(string Id, string DisplayName, IReadOnlyList<AdminModuleDependency> Dependencies)
{
    /// <summary>Creates a descriptor without dependencies.</summary>
    /// <param name="id">Unique kebab-case id.</param>
    /// <param name="displayName">Name shown in the admin UI.</param>
    public AdminModuleDescriptor(string id, string displayName)
        : this(id, displayName, [])
    {
    }
}

/// <summary>
/// A dependency on another module.
/// </summary>
/// <param name="ModuleId">The id of the required module.</param>
public sealed record AdminModuleDependency(string ModuleId);
