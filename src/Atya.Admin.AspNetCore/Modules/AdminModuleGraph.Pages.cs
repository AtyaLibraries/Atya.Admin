using System.Text.RegularExpressions;

namespace Atya.Admin.Modules;

/// <summary>ADM0020 and ADM0021: checks every declared page.</summary>
internal static partial class AdminModuleGraph
{
    [GeneratedRegex(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*(\.[a-z][a-z0-9]*(-[a-z0-9]+)*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex PageId();

    [GeneratedRegex(@"^(/([A-Za-z0-9._~-]+|\{[A-Za-z0-9_]+\}))+$", RegexOptions.CultureInvariant)]
    private static partial Regex PageRoute();

    [GeneratedRegex(@"\{([A-Za-z0-9_-]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    /// <summary>First route segments of the admin UI's own pages.</summary>
    private static readonly HashSet<string> ReservedRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "account", "login", "forgot-password", "reset-password", "accept-invite", "confirm-email",
        "users", "roles", "settings", "audit", "email", "system", "security-report",
    };

    public static void ValidatePages(IReadOnlyList<AdminPageInfo> pages, IReadOnlyList<PermissionDefinition> declaredPermissions)
    {
        var permissionNames = declaredPermissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach ((string moduleId, AdminPageDefinition page) in pages)
        {
            string id = page.Id ?? string.Empty;
            if (!PageId().IsMatch(id) || !id.StartsWith(moduleId + ".", StringComparison.Ordinal))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidPageId,
                    $"Module '{moduleId}' declares page '{id}'. Use lowercase kebab-case segments that start with the module id, for example '{moduleId}.list'.");
            }

            if (!ids.TryAdd(id, moduleId))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidPageId,
                    $"Page '{id}' is declared twice (modules '{ids[id]}' and '{moduleId}').");
            }

            string route = page.Route ?? string.Empty;
            string shape = Placeholder().Replace(route, "{}");
            if (!routes.TryAdd(shape, id))
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidPageId,
                    $"Pages '{routes[shape]}' and '{id}' both use the route '{route}'.");
            }

            string? problem = page.Problems.Count > 0 ? page.Problems[0] : PageProblem(page, permissionNames);
            if (problem is not null)
            {
                throw new AdminConfigurationException(
                    AdminErrorIds.InvalidPageDefinition,
                    $"Page '{id}' of module '{moduleId}' is invalid: {problem}");
            }
        }
    }

    private static string? PageProblem(AdminPageDefinition page, HashSet<string> permissionNames)
    {
        string route = page.Route ?? string.Empty;
        if (route == "/")
        {
            return "the route '/' is the admin's Home page.";
        }

        if (!PageRoute().IsMatch(route))
        {
            return $"the route '{route}' is not valid. Start with '/', write parameters as whole segments ('/orders/{{id}}') and no trailing slash.";
        }

        string first = route.Split('/')[1];
        if (ReservedRoutes.Contains(first))
        {
            return $"the route '{route}' clashes with a built-in page: '/{first}' is reserved.";
        }

        var parameters = Placeholder().Matches(route).Select(m => m.Groups[1].Value).ToList();
        if (parameters.Distinct(StringComparer.Ordinal).Count() != parameters.Count)
        {
            return $"the route '{route}' uses a parameter twice.";
        }

        var routeNames = parameters.ToHashSet(StringComparer.Ordinal);

        string? permission = new[] { page.Permission }
            .Concat(page.Detail?.Actions.Select(a => a.Permission) ?? [])
            .Concat(page.List?.Create is { } create ? [create.Permission] : [])
            .Concat(page.Detail?.Edit is { } edit ? [edit.Permission] : [])
            .Concat(page.Detail?.Links.Select(l => l.Permission) ?? [])
            .Concat(page.Detail?.Sections.Select(s => s.List.Create).OfType<AdminPageCreate>().Select(c => c.Permission) ?? [])
            .Concat(page.Form?.Fields.Select(f => f.UserPermission).OfType<string>() ?? [])
            .FirstOrDefault(name => name is null || !permissionNames.Contains(name));
        if (permission is not null)
        {
            return $"it requires permission '{permission}', which no module declares.";
        }

        return page.Type switch
        {
            "list" => ListProblem(page, routeNames),
            "detail" => DetailProblem(page, routeNames),
            _ => FormProblem(page.Form!, routeNames),
        };
    }

    private static string? ListProblem(AdminPageDefinition page, HashSet<string> routeNames)
    {
        AdminPageList list = page.List!;
        HashSet<string> rowNames = Union(routeNames, page.Fields);

        return EndpointProblem(list.Endpoint, routeNames)
            ?? LinkProblem(list.RowLink, rowNames, "the row link")
            ?? ColumnProblem(list.Columns, rowNames)
            ?? LinkProblem(list.Create?.Route, routeNames, "the create route");
    }

    private static string? DetailProblem(AdminPageDefinition page, HashSet<string> routeNames)
    {
        AdminPageDetail detail = page.Detail!;
        HashSet<string> objectNames = Union(routeNames, page.Fields);

        string? problem = TemplateProblem(page.Title, objectNames, "the title")
            ?? EndpointProblem(detail.Endpoint, routeNames)
            ?? detail.Fields.Select(f => FormatProblem(f.Format, objectNames, $"field '{f.Key}'")).FirstOrDefault(p => p is not null)
            ?? detail.Actions.Select(a => EndpointProblem(a.Endpoint, routeNames) ?? LinkProblem(a.After.Route, objectNames, $"the route after '{a.Label}'")).FirstOrDefault(p => p is not null)
            ?? LinkProblem(detail.Edit?.Route, objectNames, "the edit route")
            ?? detail.Links.Select(l => LinkProblem(l.Route, objectNames, $"the route of the link '{l.Label}'")).FirstOrDefault(p => p is not null);
        if (problem is not null)
        {
            return problem;
        }

        for (int i = 0; i < detail.Sections.Count; i++)
        {
            AdminPageSectionList list = detail.Sections[i].List;
            HashSet<string> rowNames = Union(objectNames, page.SectionFields[i]);
            problem = EndpointProblem(list.Endpoint, objectNames)
                ?? LinkProblem(list.RowLink, rowNames, "a section's row link")
                ?? ColumnProblem(list.Columns, rowNames)
                ?? LinkProblem(list.Create?.Route, objectNames, "a section's create route");
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    private static string? FormProblem(AdminPageForm form, HashSet<string> routeNames)
    {
        string? problem = (form.Load is null ? null : EndpointProblem(form.Load, routeNames))
            ?? EndpointProblem(form.Submit.Endpoint, routeNames);
        if (problem is not null || form.AfterSave is null)
        {
            return problem;
        }

        // AfterSave placeholders may name fields of the response body, which is not known here: only the syntax is checked.
        return LinkProblem(form.AfterSave, names: null, "the route after saving");
    }

    private static string? ColumnProblem(IReadOnlyList<AdminPageColumn> columns, HashSet<string> names) =>
        columns.Select(c => FormatProblem(c.Format, names, $"column '{c.Key}'")).FirstOrDefault(p => p is not null);

    /// <summary>The placeholders of a link or template format.</summary>
    private static string? FormatProblem(AdminPageFormat format, HashSet<string> names, string where) =>
        LinkProblem(format.Route, names, $"the link of {where}")
        ?? (format.Template is null ? null : TemplateProblem(format.Template, names, $"the template of {where}"));

    private static string? EndpointProblem(string endpoint, HashSet<string> names) =>
        endpoint.Contains('?', StringComparison.Ordinal) || endpoint.Contains('#', StringComparison.Ordinal)
            ? $"the endpoint '{endpoint}' must not contain a query string."
            : LinkProblem(endpoint, names, "an endpoint");

    /// <summary>A path template: starts with one '/', and every placeholder resolves (when <paramref name="names"/> is given).</summary>
    private static string? LinkProblem(string? template, HashSet<string>? names, string what)
    {
        if (template is null)
        {
            return null;
        }

        return !template.StartsWith('/') || template.StartsWith("//", StringComparison.Ordinal)
            ? $"{what} '{template}' must start with a single '/'."
            : TemplateProblem(template, names, what);
    }

    private static string? TemplateProblem(string template, HashSet<string>? names, string what)
    {
        string rest = Placeholder().Replace(template, string.Empty);
        if (rest.Contains('{', StringComparison.Ordinal) || rest.Contains('}', StringComparison.Ordinal))
        {
            return $"{what} '{template}' has a malformed placeholder; write '{{name}}'.";
        }

        string? unknown = names is null
            ? null
            : Placeholder().Matches(template).Select(m => m.Groups[1].Value).FirstOrDefault(name => !names.Contains(name));
        return unknown is null ? null : $"{what} '{template}' uses '{{{unknown}}}', which cannot be resolved there.";
    }

    private static HashSet<string> Union(IEnumerable<string> first, IEnumerable<string> second)
    {
        var names = first.ToHashSet(StringComparer.Ordinal);
        names.UnionWith(second);
        return names;
    }
}
