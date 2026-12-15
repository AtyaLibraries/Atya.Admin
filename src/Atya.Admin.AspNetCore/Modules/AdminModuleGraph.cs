using System.Text.RegularExpressions;
using Atya.Admin.Email;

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

    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex SettingKey();

    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailTemplateKey();

    private static readonly string[] SecretWords =
        ["password", "secret", "token", "apikey", "api-key", "connectionstring", "connection-string", "private-key"];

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
            ValidateIcon(entry);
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

    /// <summary>ADM0011–ADM0013: checks every declared setting.</summary>
    public static void ValidateSettings(IReadOnlyList<AdminSettingInfo> settings, IReadOnlyList<PermissionDefinition> declaredPermissions)
    {
        var permissionNames = declaredPermissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach ((string moduleId, SettingDefinition setting) in settings)
        {
            string key = setting.Key ?? string.Empty;
            if (!SettingKey().IsMatch(key) || !key.StartsWith(moduleId + ".", StringComparison.Ordinal))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidSettingKey,
                    $"Module '{moduleId}' declares setting '{key}'. Use lowercase dot-separated segments that start with the module id, for example '{moduleId}.general.page-size'.");
            }

            string? secret = key.Split('.').SelectMany(segment => SecretWords.Where(word => segment.Contains(word, StringComparison.Ordinal))).FirstOrDefault();
            if (secret is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidSettingKey,
                    $"Setting '{key}' of module '{moduleId}' looks like a secret (it contains '{secret}'). Settings are stored unencrypted and shown to administrators; keep secrets in configuration, user secrets or a vault.");
            }

            if (!seen.TryAdd(key, moduleId))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.DuplicateSetting,
                    $"Setting '{key}' is declared twice (modules '{seen[key]}' and '{moduleId}').");
            }

            string? problem = DefinitionProblem(setting, permissionNames);
            if (problem is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidSettingDefinition,
                    $"Setting '{key}' of module '{moduleId}' is invalid: {problem}");
            }
        }
    }

    /// <summary>ADM0015: checks every declared email template (key format and prefix, duplicates, placeholders).</summary>
    public static void ValidateEmailTemplates(IReadOnlyList<AdminEmailTemplateInfo> templates)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string? moduleId, EmailTemplateDefinition template) in templates)
        {
            string owner = moduleId ?? PlatformId;
            string key = template.Key ?? string.Empty;
            if (!EmailTemplateKey().IsMatch(key) || !key.StartsWith(owner + ".", StringComparison.Ordinal))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidEmailTemplate,
                    $"{(moduleId is null ? "The platform" : $"Module '{moduleId}'")} declares email template '{key}'. Use lowercase dot-separated segments that start with '{owner}', for example '{owner}.welcome'.");
            }

            if (!seen.TryAdd(key, owner))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidEmailTemplate,
                    $"Email template '{key}' is declared twice (owners '{seen[key]}' and '{owner}').");
            }

            var declared = new HashSet<string>(template.Placeholders ?? [], StringComparer.Ordinal);
            string? automatic = declared.FirstOrDefault(name => EmailPlaceholders.Automatic.Contains(name, StringComparer.Ordinal));
            if (automatic is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidEmailTemplate,
                    $"Email template '{key}' declares the placeholder '{{{{{automatic}}}}}', which every template gets automatically. Remove it from the declared placeholders.");
            }

            var used = new HashSet<string>(StringComparer.Ordinal);
            used.UnionWith(EmailPlaceholders.Find(template.Subject));
            used.UnionWith(EmailPlaceholders.Find(template.Html));
            used.UnionWith(EmailPlaceholders.Find(template.Text));
            used.ExceptWith(EmailPlaceholders.Automatic);

            string? undeclared = used.Where(name => !declared.Contains(name)).Order(StringComparer.Ordinal).FirstOrDefault();
            if (undeclared is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidEmailTemplate,
                    $"Email template '{key}' uses the placeholder '{{{{{undeclared}}}}}' without declaring it. Add '{undeclared}' to its placeholders.");
            }

            string? unused = declared.Where(name => !used.Contains(name)).Order(StringComparer.Ordinal).FirstOrDefault();
            if (unused is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidEmailTemplate,
                    $"Email template '{key}' declares the placeholder '{unused}' but its subject, HTML and text never use '{{{{{unused}}}}}'. Remove it or use it.");
            }
        }
    }

    /// <summary>ADM0016–ADM0019: checks every declared profile field and sorts them by order within each module.</summary>
    public static void ValidateProfileFields(List<AdminProfileFieldInfo> fields, bool usersModuleAdded)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string moduleId, ProfileFieldDefinition field) in fields)
        {
            string key = field.Key ?? string.Empty;
            if (!SettingKey().IsMatch(key) || !key.StartsWith(moduleId + ".", StringComparison.Ordinal))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidProfileFieldKey,
                    $"Module '{moduleId}' declares profile field '{key}'. Use lowercase dot-separated segments that start with the module id, for example '{moduleId}.department'.");
            }

            string? secret = key.Split('.').SelectMany(segment => SecretWords.Where(word => segment.Contains(word, StringComparison.Ordinal))).FirstOrDefault();
            if (secret is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidProfileFieldKey,
                    $"Profile field '{key}' of module '{moduleId}' looks like a secret (it contains '{secret}'). Profile values are stored unencrypted and written to the audit log.");
            }

            if (!seen.TryAdd(key, moduleId))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.DuplicateProfileField,
                    $"Profile field '{key}' is declared twice (modules '{seen[key]}' and '{moduleId}').");
            }

            string? problem = ProfileFieldProblem(field);
            if (problem is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidProfileFieldDefinition,
                    $"Profile field '{key}' of module '{moduleId}' is invalid: {problem}");
            }
        }

        if (fields.Count > 0 && !usersModuleAdded)
        {
            throw new AdminConfigurationException(
                AdminErrorIds.ProfileFieldsWithoutUsersModule,
                $"Profile fields are declared (for example '{fields[0].Definition.Key}') but the Users module is not added. Add it with admin.AddModule<UsersModule>().");
        }

        // Declaration order: modules in dependency order (the list is already in that order), then Order. OrderBy is stable.
        List<AdminProfileFieldInfo> sorted = fields.GroupBy(f => f.ModuleId, StringComparer.Ordinal)
            .SelectMany(group => group.OrderBy(f => f.Definition.Order))
            .ToList();
        fields.Clear();
        fields.AddRange(sorted);
    }

    private static string? ProfileFieldProblem(ProfileFieldDefinition field)
    {
        if (string.IsNullOrWhiteSpace(field.Label))
        {
            return "the label is empty.";
        }

        if (!Enum.IsDefined(field.Type))
        {
            return $"Type {(int)field.Type} is not defined.";
        }

        if (field.Type != ProfileFieldType.Number && (field.Min is not null || field.Max is not null))
        {
            return "Min and Max apply to Number fields only.";
        }

        if (field.Min is { } min && field.Max is { } max && min > max)
        {
            return $"Min ({min}) is greater than Max ({max}).";
        }

        if (field.MaxLength is not null && field.Type != ProfileFieldType.Text)
        {
            return "MaxLength applies to Text fields only.";
        }

        if (field.MaxLength is < 1 or > 2000)
        {
            return $"MaxLength ({field.MaxLength}) must be between 1 and 2000.";
        }

        if (field.Type != ProfileFieldType.Choice)
        {
            if (field.Options is not null)
            {
                return "Options apply to Choice fields only.";
            }
        }
        else
        {
            if (field.Options is null || field.Options.Count is < 1 or > 100)
            {
                return "a Choice field needs 1 to 100 Options.";
            }

            if (field.Options.Any(o => string.IsNullOrWhiteSpace(o) || o.Length > 100))
            {
                return "Options must be non-empty and at most 100 characters each.";
            }

            if (field.Options.Distinct(StringComparer.Ordinal).Count() != field.Options.Count)
            {
                return "Options must be distinct.";
            }
        }

        if (field.EditableBy is not (ProfileFieldEditors.Admin or ProfileFieldEditors.User or ProfileFieldEditors.AdminAndUser))
        {
            return $"EditableBy {(int)field.EditableBy} is not defined; use Admin, User or AdminAndUser.";
        }

        return null;
    }

    private static string? DefinitionProblem(SettingDefinition setting, HashSet<string> permissionNames)
    {
        if (setting.Type == SettingType.Choice && (setting.Options is null || setting.Options.Count == 0))
        {
            return "a Choice setting needs Options.";
        }

        if (setting.Min is { } min && setting.Max is { } max && min > max)
        {
            return $"Min ({min}) is greater than Max ({max}).";
        }

        if (setting.MaxLength is <= 0)
        {
            return "MaxLength must be greater than zero.";
        }

        if (setting.Permission is not null && !permissionNames.Contains(setting.Permission))
        {
            return $"it requires permission '{setting.Permission}', which no module declares.";
        }

        if (setting.DefaultValue is null)
        {
            return setting.Required ? "a required setting needs a default value." : null;
        }

        bool typeMatches = setting.Type switch
        {
            SettingType.String or SettingType.Text or SettingType.Choice => setting.DefaultValue is string,
            SettingType.Integer => setting.DefaultValue is long,
            SettingType.Boolean => setting.DefaultValue is bool,
            _ => false,
        };

        if (!typeMatches)
        {
            string expected = setting.Type switch
            {
                SettingType.Integer => "a long",
                SettingType.Boolean => "a bool",
                _ => "a string",
            };
            return $"the default value is a {setting.DefaultValue.GetType().Name}; a {setting.Type} setting needs {expected}.";
        }

        SettingValidation check = SettingValues.Validate(setting, setting.DefaultValue);
        return check.IsValid ? null : $"the default value is not valid ({check.Error})";
    }
}
