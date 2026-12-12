namespace Atya.Admin.Modules;

/// <summary>Turns a page's module-relative endpoints into API paths.</summary>
internal static class PagePaths
{
    /// <summary>The path relative to <c>/api/admin</c>, which is what the UI's API client takes: <c>"/"</c> of <c>products</c> is <c>/products</c>.</summary>
    public static string ApiPath(string moduleId, string endpoint) => "/" + moduleId + endpoint.TrimEnd('/');

    /// <summary>Every endpoint a page calls, with its method.</summary>
    public static IEnumerable<(string Method, string Endpoint)> Endpoints(AdminPageDefinition page)
    {
        string get = HttpMethod.Get.Method;
        if (page.List is { } list)
        {
            yield return (get, list.Endpoint);
        }

        if (page.Detail is { } detail)
        {
            yield return (get, detail.Endpoint);
            foreach (AdminPageAction action in detail.Actions)
            {
                yield return (action.Method.ToUpperInvariant(), action.Endpoint);
            }

            foreach (AdminPageSection section in detail.Sections)
            {
                yield return (get, section.List.Endpoint);
            }
        }

        if (page.Form is { } form)
        {
            if (form.Load is not null)
            {
                yield return (get, form.Load);
            }

            yield return (form.Submit.Method, form.Submit.Endpoint);
        }
    }

    public static AdminPageResponse ToResponse(AdminPageInfo info)
    {
        (string moduleId, AdminPageDefinition page) = info;
        return new AdminPageResponse(
            page.Id,
            moduleId,
            page.Route,
            page.Title,
            page.Permission,
            page.Type,
            page.List is null ? null : page.List with { Endpoint = ApiPath(moduleId, page.List.Endpoint) },
            page.Detail is null ? null : page.Detail with
            {
                Endpoint = ApiPath(moduleId, page.Detail.Endpoint),
                Actions = [.. page.Detail.Actions.Select(a => a with { Endpoint = ApiPath(moduleId, a.Endpoint) })],
                Sections = [.. page.Detail.Sections.Select(s => s with { List = s.List with { Endpoint = ApiPath(moduleId, s.List.Endpoint) } })],
            },
            page.Form is null ? null : page.Form with
            {
                Load = page.Form.Load is null ? null : ApiPath(moduleId, page.Form.Load),
                Submit = page.Form.Submit with { Endpoint = ApiPath(moduleId, page.Form.Submit.Endpoint) },
            });
    }
}
