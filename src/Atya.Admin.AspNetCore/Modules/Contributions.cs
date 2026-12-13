namespace Atya.Admin.Modules;

/// <summary>
/// Collects what modules add to the admin. Declarations only; runtime data comes from services.
/// </summary>
public interface IAdminContributions
{
    /// <summary>Adds an item to the admin sidebar.</summary>
    /// <param name="item">The navigation item.</param>
    void Navigation(NavigationItem item);

    /// <summary>Declares a permission the module checks.</summary>
    /// <param name="permission">The permission. Its name must start with the module id, for example <c>orders.refund</c>.</param>
    void Permission(PermissionDefinition permission);

    /// <summary>Declares a setting administrators can change on the Settings page.</summary>
    /// <param name="definition">The setting. Its key must start with the module id, for example <c>orders.checkout.max-items</c>. Never declare secrets.</param>
    void Setting(SettingDefinition definition);

    /// <summary>Declares a custom user profile field shown on the user page, on My account and optionally in the Users list. Requires the Users module.</summary>
    /// <param name="definition">The field. Its key must start with the module id, for example <c>orders.department</c>. Never declare secrets.</param>
    void ProfileField(ProfileFieldDefinition definition);

    /// <summary>Declares a list, detail or form page the admin UI draws. Build the definition with <see cref="AdminPage"/>.</summary>
    /// <param name="definition">The page. Its id must start with the module id, for example <c>orders.list</c>.</param>
    void Page(AdminPageDefinition definition);

    /// <summary>Declares an email template the module sends through <see cref="Atya.Admin.Email.IAdminEmailSender"/>.</summary>
    /// <param name="definition">The template. Its key must start with the module id, for example <c>orders.shipped</c>.</param>
    void EmailTemplate(Atya.Admin.Email.EmailTemplateDefinition definition);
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
/// <param name="Permission">Permission required to see the item; <see langword="null"/> means every administrator.</param>
public sealed record NavigationItem(
    string Id,
    string Label,
    string Route,
    string? Icon = null,
    string Group = "General",
    int Order = 0,
    string? Permission = null);

/// <summary>
/// A permission a module checks.
/// </summary>
/// <param name="Name">Lowercase dot-separated name starting with the module id, for example <c>system.info.read</c>.</param>
/// <param name="DisplayName">Text shown when granting it, for example "View system information".</param>
/// <param name="IsDangerous">Marks permissions that change security or data in bulk; the UI highlights them.</param>
public sealed record PermissionDefinition(string Name, string DisplayName, bool IsDangerous = false);

/// <summary>Navigation item together with the module that declared it.</summary>
internal sealed record ModuleNavigationItem(string ModuleId, NavigationItem Item);

/// <summary>Permission together with the module that declared it.</summary>
internal sealed record ModulePermission(string ModuleId, PermissionDefinition Permission);

internal sealed class AdminContributions(
    string moduleId,
    List<ModuleNavigationItem> navigation,
    List<ModulePermission> permissions,
    List<AdminSettingInfo> settings,
    List<Atya.Admin.Email.AdminEmailTemplateInfo> emailTemplates,
    List<AdminProfileFieldInfo>? profileFields = null,
    List<AdminPageInfo>? pages = null) : IAdminContributions
{
    public void Page(AdminPageDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        (pages ?? throw new InvalidOperationException("Pages are not collected here.")).Add(new AdminPageInfo(moduleId, definition));
    }

    public void Navigation(NavigationItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        navigation.Add(new ModuleNavigationItem(moduleId, item));
    }

    public void Permission(PermissionDefinition permission)
    {
        ArgumentNullException.ThrowIfNull(permission);
        permissions.Add(new ModulePermission(moduleId, permission));
    }

    public void Setting(SettingDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        settings.Add(new AdminSettingInfo(moduleId, definition));
    }

    public void ProfileField(ProfileFieldDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        (profileFields ?? throw new InvalidOperationException("Profile fields are not collected here.")).Add(new AdminProfileFieldInfo(moduleId, definition));
    }

    public void EmailTemplate(Atya.Admin.Email.EmailTemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        emailTemplates.Add(new Atya.Admin.Email.AdminEmailTemplateInfo(moduleId, definition));
    }
}
