using System.Text.RegularExpressions;

namespace Atya.Admin.Modules;

/// <summary>
/// Validates module descriptors (ADM0001–ADM0004) and orders modules so dependencies come first.
/// </summary>
internal static partial class AdminModuleGraph
{
    /// <summary>Module id reserved for the platform's own declarations.</summary>
    public const string PlatformId = "admin";

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex KebabCase();

    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex PermissionName();

    public static IReadOnlyList<IAdminModule> Order(IReadOnlyList<IAdminModule> modules)
    {
        var byId = new Dictionary<string, IAdminModule>(StringComparer.Ordinal);
        foreach (IAdminModule module in modules)
        {
            string id = module.Descriptor.Id;
            if (string.IsNullOrEmpty(id) || !KebabCase().IsMatch(id) || id == PlatformId)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidModuleId,
                    $"Module {module.GetType().Name} has id '{id}'. Use lowercase kebab-case, for example 'users' or 'order-history'; 'admin' is reserved for the platform.");
            }

            if (!byId.TryAdd(id, module))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.DuplicateModuleId,
                    $"Modules {byId[id].GetType().Name} and {module.GetType().Name} both use the id '{id}'. Module ids must be unique.");
            }
        }

        foreach (IAdminModule module in modules)
        {
            foreach (AdminModuleDependency dependency in module.Descriptor.Dependencies)
            {
                if (!byId.ContainsKey(dependency.ModuleId))
                {
                    throw new AdminConfigurationException(
                        AdminErrorIds.MissingDependency,
                        $"Module '{module.Descriptor.Id}' requires module '{dependency.ModuleId}', which is not registered. Add it with admin.AddModule<...>().");
                }
            }
        }

        var ordered = new List<IAdminModule>(modules.Count);
        var state = new Dictionary<string, bool>(StringComparer.Ordinal); // false = visiting, true = done
        var path = new Stack<string>();

        foreach (IAdminModule module in modules)
        {
            Visit(module);
        }

        return ordered;

        void Visit(IAdminModule module)
        {
            string id = module.Descriptor.Id;
            if (state.TryGetValue(id, out bool done))
            {
                if (!done)
                {
                    string cycle = string.Join(" -> ", path.Reverse().SkipWhile(p => p != id).Append(id));
                    throw new AdminConfigurationException(AdminErrorIds.DependencyCycle, $"Modules depend on each other in a cycle: {cycle}.");
                }

                return;
            }

            state[id] = false;
            path.Push(id);
            foreach (AdminModuleDependency dependency in module.Descriptor.Dependencies)
            {
                Visit(byId[dependency.ModuleId]);
            }

            path.Pop();
            state[id] = true;
            ordered.Add(module);
        }
    }

    public static IReadOnlyList<NavigationItem> SortNavigation(IReadOnlyList<ModuleNavigationItem> items)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ModuleNavigationItem entry in items)
        {
            if (!seen.TryAdd(entry.Item.Id, entry.ModuleId))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.DuplicateNavigationId,
                    $"Navigation id '{entry.Item.Id}' is declared by module '{seen[entry.Item.Id]}' and module '{entry.ModuleId}'. Use '{{moduleId}}.{{name}}' ids.");
            }
        }

        return items
            .Select(entry => entry.Item)
            .OrderBy(item => item.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Order)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<PermissionDefinition> ValidatePermissions(IReadOnlyList<ModulePermission> permissions)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string moduleId, PermissionDefinition permission) in permissions)
        {
            string name = permission.Name ?? string.Empty;
            if (!PermissionName().IsMatch(name) || !name.StartsWith(moduleId + ".", StringComparison.Ordinal))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidPermissionName,
                    $"Module '{moduleId}' declares permission '{name}'. Use lowercase dot-separated names that start with the module id, for example '{moduleId}.orders.read'.");
            }

            if (!seen.TryAdd(name, moduleId))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.DuplicatePermission,
                    $"Permission '{name}' is declared twice (modules '{seen[name]}' and '{moduleId}').");
            }
        }

        return permissions.Select(p => p.Permission).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
    }

    public static void ValidateNavigationPermissions(IReadOnlyList<NavigationItem> navigation, IReadOnlyList<PermissionDefinition> declared)
    {
        var names = declared.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (NavigationItem item in navigation)
        {
            if (item.Permission is not null && !names.Contains(item.Permission))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.UndeclaredNavigationPermission,
                    $"Navigation item '{item.Id}' requires permission '{item.Permission}', which no module declares.");
            }
        }
    }
}
