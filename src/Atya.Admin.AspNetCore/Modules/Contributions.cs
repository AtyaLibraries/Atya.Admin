namespace Atya.Admin.Modules;

/// <summary>
/// Collects what modules add to the admin. Declarations only; runtime data comes from services.
/// </summary>
public interface IAdminContributions
{
    /// <summary>Adds an item to the admin sidebar.</summary>
    /// <param name="item">The navigation item.</param>
    void Navigation(NavigationItem item);
}

/// <summary>
/// A sidebar entry.
/// </summary>
/// <param name="Id">Unique id, conventionally <c>{moduleId}.{name}</c>.</param>
/// <param name="Label">Text shown in the sidebar.</param>
/// <param name="Route">UI route relative to the admin base path, for example <c>/system</c>.</param>
/// <param name="Icon">Lucide icon name in kebab-case, for example <c>server</c>.</param>
/// <param name="Group">Sidebar group label.</param>
/// <param name="Order">Sort order inside the group (ascending).</param>
public sealed record NavigationItem(
    string Id,
    string Label,
    string Route,
    string? Icon = null,
    string Group = "General",
    int Order = 0);

/// <summary>Navigation item together with the module that declared it.</summary>
/// <param name="ModuleId">The declaring module.</param>
/// <param name="Item">The navigation item.</param>
internal sealed record ModuleNavigationItem(string ModuleId, NavigationItem Item);

internal sealed class AdminContributions(string moduleId, List<ModuleNavigationItem> navigation) : IAdminContributions
{
    public void Navigation(NavigationItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        navigation.Add(new ModuleNavigationItem(moduleId, item));
    }
}
