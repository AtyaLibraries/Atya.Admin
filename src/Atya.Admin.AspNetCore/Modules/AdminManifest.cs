using System.Reflection;

namespace Atya.Admin.Modules;

/// <summary>
/// Read-only view of everything registered with the admin platform. Built once at startup.
/// </summary>
public interface IAdminManifest
{
    /// <summary>Gets the platform version.</summary>
    string PlatformVersion { get; }

    /// <summary>Gets the registered modules in dependency order.</summary>
    IReadOnlyList<AdminModuleInfo> Modules { get; }

    /// <summary>Gets the sidebar items, sorted by group, order and label.</summary>
    IReadOnlyList<NavigationItem> Navigation { get; }

    /// <summary>Gets every declared permission (platform and modules), sorted by name.</summary>
    IReadOnlyList<PermissionDefinition> Permissions { get; }

    /// <summary>Gets every declared setting with its module, in module order and declaration order.</summary>
    IReadOnlyList<AdminSettingInfo> Settings { get; }

    /// <summary>Gets every declared custom profile field with its module, in module order, then <see cref="ProfileFieldDefinition.Order"/>.</summary>
    IReadOnlyList<AdminProfileFieldInfo> ProfileFields { get; }

    /// <summary>Gets every declared email template (platform first, then modules in order).</summary>
    IReadOnlyList<Atya.Admin.Email.AdminEmailTemplateInfo> EmailTemplates { get; }

    /// <summary>Gets every declared page with its module, in module order and declaration order.</summary>
    IReadOnlyList<AdminPageInfo> Pages { get; }
}

/// <summary>
/// A registered module.
/// </summary>
/// <param name="Id">Module id.</param>
/// <param name="DisplayName">Display name.</param>
/// <param name="Version">Version of the module's assembly.</param>
/// <param name="Dependencies">Ids of required modules.</param>
public sealed record AdminModuleInfo(string Id, string DisplayName, string Version, IReadOnlyList<string> Dependencies);

internal sealed class AdminManifest(
    IReadOnlyList<IAdminModule> modules,
    IReadOnlyList<AdminModuleInfo> moduleInfos,
    IReadOnlyList<NavigationItem> navigation,
    IReadOnlyList<PermissionDefinition> permissions,
    IReadOnlyList<AdminSettingInfo> settings,
    IReadOnlyList<Atya.Admin.Email.AdminEmailTemplateInfo>? emailTemplates = null,
    IReadOnlyList<AdminProfileFieldInfo>? profileFields = null,
    IReadOnlyList<AdminPageInfo>? pages = null) : IAdminManifest
{
    public string PlatformVersion { get; } = VersionOf(typeof(AdminManifest).Assembly);

    public IReadOnlyList<AdminModuleInfo> Modules => moduleInfos;

    public IReadOnlyList<NavigationItem> Navigation => navigation;

    public IReadOnlyList<PermissionDefinition> Permissions => permissions;

    public IReadOnlyList<AdminSettingInfo> Settings => settings;

    public IReadOnlyList<AdminProfileFieldInfo> ProfileFields { get; } = profileFields ?? [];

    public IReadOnlyList<Atya.Admin.Email.AdminEmailTemplateInfo> EmailTemplates { get; } = emailTemplates ?? [];

    public IReadOnlyList<AdminPageInfo> Pages { get; } = pages ?? [];

    /// <summary>Module instances in dependency order, for endpoint mapping.</summary>
    internal IReadOnlyList<IAdminModule> ModuleInstances => modules;

    internal static string VersionOf(Assembly assembly)
    {
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            int plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus > 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
