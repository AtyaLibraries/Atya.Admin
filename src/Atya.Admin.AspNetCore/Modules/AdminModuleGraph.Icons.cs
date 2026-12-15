namespace Atya.Admin.Modules;

/// <summary>ADM0025: navigation items name only icons the admin UI has.</summary>
internal static partial class AdminModuleGraph
{
    /// <summary>The icon set of <c>frontend/admin/src/shell/icons.ts</c>; a test keeps the two equal.</summary>
    internal static readonly IReadOnlySet<string> NavigationIcons = new SortedSet<string>(StringComparer.Ordinal)
    {
        "blocks", "chart-column", "file-text", "house", "key-round", "layout-dashboard", "mail", "package",
        "scroll-text", "server", "settings", "shield", "shield-alert", "shopping-cart", "ticket", "users",
    };

    private static void ValidateIcon(ModuleNavigationItem entry)
    {
        if (entry.Item.Icon is { } icon && !NavigationIcons.Contains(icon))
        {
            throw new AdminConfigurationException(
                AdminErrorIds.UnknownNavigationIcon,
                $"Navigation item '{entry.Item.Id}' of module '{entry.ModuleId}' uses the unknown icon '{icon}'. Use one of: {string.Join(", ", NavigationIcons)}; or leave Icon unset.");
        }
    }
}
