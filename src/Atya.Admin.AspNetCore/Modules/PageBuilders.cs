using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Atya.Admin.Modules;

/// <summary>Builds one declared page. Pass it to <see cref="AdminPageContributionsExtensions.Page"/>.</summary>
public interface IAdminPageBuilder
{
    /// <summary>Creates the definition. What is wrong with it is reported at startup (ADM0021).</summary>
    /// <returns>The definition.</returns>
    AdminPageDefinition Build();
}

/// <summary>A related list of a detail page. Build one with <see cref="ListSection.Of{TRow}"/>.</summary>
public interface IListSectionBuilder
{
    internal SectionParts BuildSection();
}

/// <summary>Adds built pages to the contributions.</summary>
public static class AdminPageContributionsExtensions
{
    /// <summary>Declares a list, detail or form page.</summary>
    /// <param name="contributions">The contribution collector.</param>
    /// <param name="builder">A builder from <see cref="AdminPage"/>.</param>
    public static void Page(this IAdminContributions contributions, IAdminPageBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        ArgumentNullException.ThrowIfNull(builder);
        contributions.Page(builder.Build());
    }
}

/// <summary>
/// Declares pages the admin UI draws itself. Endpoints are written relative to the module's API group (<c>"/"</c>, <c>"/{id}"</c>);
/// routes are UI routes such as <c>/orders/{id}</c>. Columns and fields are chosen with expressions; their key is the JSON property name.
/// </summary>
public static class AdminPage
{
    /// <summary>A paged table with sort, search, filters, row link and create button.</summary>
    /// <typeparam name="TRow">The row the list endpoint returns.</typeparam>
    /// <param name="id">Unique id <c>{moduleId}.{name}</c>.</param>
    /// <param name="route">UI route, for example <c>/orders</c>.</param>
    /// <param name="title">Page title.</param>
    /// <param name="permission">Permission needed to open the page.</param>
    /// <returns>The builder.</returns>
    public static ListPageBuilder<TRow> List<TRow>(string id, string route, string title, string permission) => new(id, route, title, permission);

    /// <summary>One object with its fields, actions, an edit button and related lists.</summary>
    /// <typeparam name="T">The object the endpoint returns.</typeparam>
    /// <param name="id">Unique id <c>{moduleId}.{name}</c>.</param>
    /// <param name="route">UI route, for example <c>/orders/{id}</c>.</param>
    /// <param name="title">Page title; may use <c>{field}</c>.</param>
    /// <param name="permission">Permission needed to open the page.</param>
    /// <returns>The builder.</returns>
    public static DetailPageBuilder<T> Detail<T>(string id, string route, string title, string permission) => new(id, route, title, permission);

    /// <summary>A create or edit form.</summary>
    /// <typeparam name="TInput">The body the submit endpoint accepts.</typeparam>
    /// <param name="id">Unique id <c>{moduleId}.{name}</c>.</param>
    /// <param name="route">UI route, for example <c>/orders/new</c>.</param>
    /// <param name="title">Page title.</param>
    /// <param name="permission">Permission needed to open the page.</param>
    /// <returns>The builder.</returns>
    public static FormPageBuilder<TInput> Form<TInput>(string id, string route, string title, string permission) => new(id, route, title, permission);
}

/// <summary>Creates related lists for <see cref="DetailPageBuilder{T}.Section"/>.</summary>
public static class ListSection
{
    /// <summary>A list shown inside a detail page.</summary>
    /// <typeparam name="TRow">The row the list endpoint returns.</typeparam>
    /// <returns>The builder.</returns>
    public static ListSectionBuilder<TRow> Of<TRow>() => new();
}

/// <summary>Builds a list page.</summary>
/// <typeparam name="TRow">The row type.</typeparam>
public sealed class ListPageBuilder<TRow> : IAdminPageBuilder
{
    private readonly string id;
    private readonly string route;
    private readonly string title;
    private readonly string permission;
    private readonly ListParts<TRow> list = new();
    private AdminPageCreate? create;

    internal ListPageBuilder(string id, string route, string title, string permission) =>
        (this.id, this.route, this.title, this.permission) = (id, route, title, permission);

    /// <summary>Sets the paged <c>GET</c> endpoint.</summary>
    /// <param name="endpoint">Relative to the module's API group.</param>
    /// <returns>The same builder.</returns>
    public ListPageBuilder<TRow> From(string endpoint)
    {
        list.Endpoint = endpoint;
        return this;
    }

    /// <summary>Adds a column.</summary>
    /// <typeparam name="TValue">The property type.</typeparam>
    /// <param name="property">The property, for example <c>o =&gt; o.Total</c>.</param>
    /// <param name="label">Heading.</param>
    /// <param name="format">How values are shown; the default follows the property type.</param>
    /// <param name="sortable">Whether the user can sort by it.</param>
    /// <returns>The same builder.</returns>
    public ListPageBuilder<TRow> Column<TValue>(Expression<Func<TRow, TValue>> property, string label, ValueFormat? format = null, bool sortable = true)
    {
        list.Column(property, label, format, sortable);
        return this;
    }

    /// <summary>Adds a search box.</summary>
    /// <param name="placeholder">Hint text.</param>
    /// <returns>The same builder.</returns>
    public ListPageBuilder<TRow> Search(string? placeholder = null)
    {
        list.Search = new AdminPageSearch(placeholder);
        return this;
    }

    /// <summary>
    /// Adds a filter: a choice for a string or enum with <paramref name="options"/>, yes/no for a <see cref="bool"/>,
    /// a date range for a <see cref="DateOnly"/> or <see cref="DateTimeOffset"/>.
    /// </summary>
    /// <typeparam name="TValue">The property type.</typeparam>
    /// <param name="property">The property.</param>
    /// <param name="label">Label.</param>
    /// <param name="options">The values of a choice filter, with labels if wanted (see <see cref="Choices"/>).</param>
    /// <returns>The same builder.</returns>
    public ListPageBuilder<TRow> Filter<TValue>(Expression<Func<TRow, TValue>> property, string label, IReadOnlyList<Choice>? options = null)
    {
        list.Filter(property, label, options);
        return this;
    }

    /// <summary>Sets the initial sort.</summary>
    /// <typeparam name="TValue">The property type.</typeparam>
    /// <param name="property">The property.</param>
    /// <param name="descending">Largest or newest first.</param>
    /// <returns>The same builder.</returns>
    public ListPageBuilder<TRow> DefaultSort<TValue>(Expression<Func<TRow, TValue>> property, bool descending = false)
    {
        list.DefaultSort(property, descending);
        return this;
    }

    /// <summary>Makes a row open another page.</summary>
    /// <param name="routeTemplate">For example <c>/orders/{id}</c>.</param>
    /// <returns>The same builder.</returns>
    public ListPageBuilder<TRow> RowLink(string routeTemplate)
    {
        list.RowLink = routeTemplate;
        return this;
    }

    /// <summary>Adds a create button.</summary>
    /// <param name="label">Button text.</param>
    /// <param name="route">UI route of the create form.</param>
    /// <param name="permission">Permission needed to see it.</param>
    /// <returns>The same builder.</returns>
    public ListPageBuilder<TRow> Create(string label, string route, string permission)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            list.Problems.Add("the create button has no label.");
        }

        create = new AdminPageCreate(label ?? string.Empty, route ?? string.Empty, permission ?? string.Empty);
        return this;
    }

    /// <inheritdoc />
    public AdminPageDefinition Build()
    {
        List<string> problems = [.. list.Problems];
        PageParts.CheckTitle(title, problems);
        list.CheckComplete(problems, "the list");

        return new AdminPageDefinition(id, route, title, permission, "list")
        {
            List = new AdminPageList(
                list.Endpoint ?? string.Empty,
                [.. list.Columns],
                list.Search,
                [.. list.Filters],
                list.Sort,
                list.RowLink,
                create),
            Fields = PageProperties.NamesOf(typeof(TRow)),
            Problems = problems,
        };
    }
}

/// <summary>Builds a related list of a detail page.</summary>
/// <typeparam name="TRow">The row type.</typeparam>
public sealed class ListSectionBuilder<TRow> : IListSectionBuilder
{
    private readonly ListParts<TRow> list = new();
    private AdminPageCreate? create;

    internal ListSectionBuilder()
    {
    }

    /// <summary>Sets the paged <c>GET</c> endpoint; placeholders may name route parameters or fields of the parent object.</summary>
    /// <param name="endpoint">Relative to the module's API group, for example <c>/{id}/movements</c>.</param>
    /// <returns>The same builder.</returns>
    public ListSectionBuilder<TRow> From(string endpoint)
    {
        list.Endpoint = endpoint;
        return this;
    }

    /// <inheritdoc cref="ListPageBuilder{TRow}.Column" />
    public ListSectionBuilder<TRow> Column<TValue>(Expression<Func<TRow, TValue>> property, string label, ValueFormat? format = null, bool sortable = true)
    {
        list.Column(property, label, format, sortable);
        return this;
    }

    /// <inheritdoc cref="ListPageBuilder{TRow}.Search" />
    public ListSectionBuilder<TRow> Search(string? placeholder = null)
    {
        list.Search = new AdminPageSearch(placeholder);
        return this;
    }

    /// <inheritdoc cref="ListPageBuilder{TRow}.Filter" />
    public ListSectionBuilder<TRow> Filter<TValue>(Expression<Func<TRow, TValue>> property, string label, IReadOnlyList<Choice>? options = null)
    {
        list.Filter(property, label, options);
        return this;
    }

    /// <inheritdoc cref="ListPageBuilder{TRow}.DefaultSort" />
    public ListSectionBuilder<TRow> DefaultSort<TValue>(Expression<Func<TRow, TValue>> property, bool descending = false)
    {
        list.DefaultSort(property, descending);
        return this;
    }

    /// <inheritdoc cref="ListPageBuilder{TRow}.RowLink" />
    public ListSectionBuilder<TRow> RowLink(string routeTemplate)
    {
        list.RowLink = routeTemplate;
        return this;
    }

    /// <summary>Adds a "new" button to the section.</summary>
    /// <param name="label">Button text.</param>
    /// <param name="route">UI route template of the create form; placeholders come from route parameters and the parent object.</param>
    /// <param name="permission">Permission needed to see it.</param>
    /// <returns>The same builder.</returns>
    public ListSectionBuilder<TRow> Create(string label, string route, string permission)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            list.Problems.Add("a section's create button has no label.");
        }

        create = new AdminPageCreate(label ?? string.Empty, route ?? string.Empty, permission ?? string.Empty);
        return this;
    }

    SectionParts IListSectionBuilder.BuildSection()
    {
        List<string> problems = [.. list.Problems];
        list.CheckComplete(problems, "a section");

        return new SectionParts(
            new AdminPageSectionList(list.Endpoint ?? string.Empty, [.. list.Columns], list.Search, [.. list.Filters], list.Sort, list.RowLink, create),
            PageProperties.NamesOf(typeof(TRow)),
            problems);
    }
}

/// <summary>Builds a detail page.</summary>
/// <typeparam name="T">The object type.</typeparam>
public sealed class DetailPageBuilder<T> : IAdminPageBuilder
{
    private readonly string id;
    private readonly string route;
    private readonly string title;
    private readonly string permission;
    private readonly List<string> problems = [];
    private readonly List<AdminPageDetailField> fields = [];
    private readonly List<AdminPageAction> actions = [];
    private readonly List<(string Title, IListSectionBuilder List)> sections = [];
    private readonly List<AdminPageLink> links = [];
    private string? endpoint;
    private AdminPageEdit? edit;

    internal DetailPageBuilder(string id, string route, string title, string permission) =>
        (this.id, this.route, this.title, this.permission) = (id, route, title, permission);

    /// <summary>Sets the <c>GET</c> endpoint that returns the object.</summary>
    /// <param name="endpoint">Relative to the module's API group, for example <c>/{id}</c>.</param>
    /// <returns>The same builder.</returns>
    public DetailPageBuilder<T> From(string endpoint)
    {
        this.endpoint = endpoint;
        return this;
    }

    /// <summary>Shows a property.</summary>
    /// <typeparam name="TValue">The property type.</typeparam>
    /// <param name="property">The property.</param>
    /// <param name="label">Label.</param>
    /// <param name="format">How the value is shown; the default follows the property type.</param>
    /// <returns>The same builder.</returns>
    public DetailPageBuilder<T> Field<TValue>(Expression<Func<T, TValue>> property, string label, ValueFormat? format = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (PageParts.Select(property, typeof(T), problems) is { } selected)
        {
            PageParts.CheckLabel(label, selected.Name, problems);
            PageParts.CheckDuplicate(fields.Select(f => f.Key), selected.Key, "field", problems);
            fields.Add(new AdminPageDetailField(selected.Key, label ?? string.Empty, PageParts.Format(selected, format, typeof(T), problems)));
        }

        return this;
    }

    /// <summary>Adds a button that calls an endpoint without a body.</summary>
    /// <param name="label">Button text.</param>
    /// <param name="method">HTTP method, for example <see cref="HttpMethod.Post"/>.</param>
    /// <param name="endpoint">Relative to the module's API group, for example <c>/{id}/cancel</c>.</param>
    /// <param name="permission">Permission needed to see it.</param>
    /// <param name="confirm">A question asked first.</param>
    /// <param name="dangerous">Shows it in the dangerous style.</param>
    /// <param name="after">What happens on success (default: reload).</param>
    /// <param name="visibleWhen">A <see cref="bool"/> property of the object; the button is shown only when it is <see langword="true"/>.</param>
    /// <returns>The same builder.</returns>
    public DetailPageBuilder<T> Action(
        string label,
        HttpMethod method,
        string endpoint,
        string permission,
        string? confirm = null,
        bool dangerous = false,
        AfterAction? after = null,
        Expression<Func<T, bool>>? visibleWhen = null)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (string.IsNullOrWhiteSpace(label))
        {
            problems.Add("an action has no label.");
        }

        AfterAction next = after ?? AfterAction.Reload;
        actions.Add(new AdminPageAction(
            label ?? string.Empty,
            method.Method,
            endpoint ?? string.Empty,
            permission ?? string.Empty,
            confirm,
            dangerous,
            new AdminPageAfter(next.Route is null ? "reload" : "route", next.Route),
            VisibleKey(visibleWhen)));
        return this;
    }

    /// <summary>Adds a button that opens another UI page.</summary>
    /// <param name="label">Button text.</param>
    /// <param name="routeTemplate">UI route template, for example <c>/tickets/{id}/comments/new</c>.</param>
    /// <param name="permission">Permission needed to see it.</param>
    /// <param name="visibleWhen">A <see cref="bool"/> property of the object; the button is shown only when it is <see langword="true"/>.</param>
    /// <returns>The same builder.</returns>
    public DetailPageBuilder<T> Link(string label, string routeTemplate, string permission, Expression<Func<T, bool>>? visibleWhen = null)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            problems.Add("a link has no label.");
        }

        links.Add(new AdminPageLink(label ?? string.Empty, routeTemplate ?? string.Empty, permission ?? string.Empty, VisibleKey(visibleWhen)));
        return this;
    }

    private string? VisibleKey(Expression<Func<T, bool>>? visibleWhen) =>
        visibleWhen is null ? null : PageParts.Select(visibleWhen, typeof(T), problems)?.Key;

    /// <summary>Adds an edit button.</summary>
    /// <param name="route">UI route of the edit form, for example <c>/orders/{id}/edit</c>.</param>
    /// <param name="permission">Permission needed to see it.</param>
    /// <returns>The same builder.</returns>
    public DetailPageBuilder<T> Edit(string route, string permission)
    {
        edit = new AdminPageEdit(route ?? string.Empty, permission ?? string.Empty);
        return this;
    }

    /// <summary>Adds a related list.</summary>
    /// <param name="title">Heading.</param>
    /// <param name="list">A list from <see cref="ListSection.Of{TRow}"/>.</param>
    /// <returns>The same builder.</returns>
    public DetailPageBuilder<T> Section(string title, IListSectionBuilder list)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (string.IsNullOrWhiteSpace(title))
        {
            problems.Add("a section has no title.");
        }

        sections.Add((title ?? string.Empty, list));
        return this;
    }

    /// <inheritdoc />
    public AdminPageDefinition Build()
    {
        List<string> all = [.. problems];
        PageParts.CheckTitle(title, all);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            all.Add("it has no From(endpoint).");
        }

        var built = sections.Select(s => (s.Title, Parts: s.List.BuildSection())).ToList();
        all.AddRange(built.SelectMany(s => s.Parts.Problems));

        return new AdminPageDefinition(id, route, title, permission, "detail")
        {
            Detail = new AdminPageDetail(
                endpoint ?? string.Empty,
                [.. fields],
                [.. actions],
                edit,
                [.. built.Select(s => new AdminPageSection(s.Title, s.Parts.List))],
                [.. links]),
            Fields = PageProperties.NamesOf(typeof(T)),
            SectionFields = [.. built.Select(s => s.Parts.Fields)],
            Problems = all,
        };
    }
}

/// <summary>Builds a form page.</summary>
/// <typeparam name="TInput">The body the submit endpoint accepts.</typeparam>
public sealed class FormPageBuilder<TInput> : IAdminPageBuilder
{
    private readonly string id;
    private readonly string route;
    private readonly string title;
    private readonly string permission;
    private readonly List<string> problems = [];
    private readonly List<AdminPageFormField> fields = [];
    private string? load;
    private AdminPageSubmit? submit;
    private string? afterSave;

    internal FormPageBuilder(string id, string route, string title, string permission) =>
        (this.id, this.route, this.title, this.permission) = (id, route, title, permission);

    /// <summary>Sets the <c>GET</c> endpoint that returns the current values (for an edit form).</summary>
    /// <param name="endpoint">Relative to the module's API group.</param>
    /// <returns>The same builder.</returns>
    public FormPageBuilder<TInput> Load(string endpoint)
    {
        load = endpoint;
        return this;
    }

    /// <summary>Sets where the values are sent as JSON.</summary>
    /// <param name="method"><see cref="HttpMethod.Post"/> or <see cref="HttpMethod.Put"/>.</param>
    /// <param name="endpoint">Relative to the module's API group.</param>
    /// <returns>The same builder.</returns>
    public FormPageBuilder<TInput> Submit(HttpMethod method, string endpoint)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (method != HttpMethod.Post && method != HttpMethod.Put)
        {
            problems.Add($"Submit uses {method.Method}; a form sends POST or PUT.");
        }

        submit = new AdminPageSubmit(method.Method, endpoint ?? string.Empty);
        return this;
    }

    /// <summary>
    /// Adds an input. Its kind follows the property type: <see cref="string"/> text, integers and decimals a number
    /// (money with <paramref name="currency"/>), <see cref="DateOnly"/> a date, <see cref="bool"/> yes/no; any type with <paramref name="options"/> a choice;
    /// a <see cref="Guid"/> with <see cref="FormInput.User"/> a user picker.
    /// </summary>
    /// <typeparam name="TValue">The property type.</typeparam>
    /// <param name="property">The property.</param>
    /// <param name="label">Label.</param>
    /// <param name="required">Whether an empty value is refused. Default: <see langword="true"/> for non-nullable properties except <see cref="bool"/>.</param>
    /// <param name="maxLength">Text: maximum length.</param>
    /// <param name="min">Number: smallest value.</param>
    /// <param name="max">Number: largest value.</param>
    /// <param name="options">The values of a choice, with labels if wanted (see <see cref="Choices"/>).</param>
    /// <param name="multiline">Text: a long text box.</param>
    /// <param name="description">Help text.</param>
    /// <param name="currency">Number: shows it as money in this three-letter currency.</param>
    /// <param name="input">A special input, for example <see cref="FormInput.User"/>.</param>
    /// <param name="defaultValue">
    /// The starting value of a new form (one without <see cref="Load"/>; a form that loads its values ignores it).
    /// It must fit the property: a string, a number, a <see cref="DateOnly"/>, a <see cref="bool"/>, or one of the option values.
    /// </param>
    /// <returns>The same builder.</returns>
    public FormPageBuilder<TInput> Field<TValue>(
        Expression<Func<TInput, TValue>> property,
        string label,
        bool? required = null,
        int? maxLength = null,
        decimal? min = null,
        decimal? max = null,
        IReadOnlyList<Choice>? options = null,
        bool multiline = false,
        string? description = null,
        string? currency = null,
        FormInput? input = null,
        object? defaultValue = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (PageParts.Select(property, typeof(TInput), problems) is not { } selected)
        {
            return this;
        }

        string name = selected.Name;
        Type type = selected.Type;
        PageParts.CheckLabel(label, name, problems);
        PageParts.CheckDuplicate(fields.Select(f => f.Key), selected.Key, "field", problems);

        string kind;
        if (input is not null)
        {
            kind = "user";
            if (type != typeof(Guid))
            {
                problems.Add($"field '{name}' is a {type.Name}; a user input needs a Guid.");
            }

            if (options is not null)
            {
                problems.Add($"field '{name}' is a user input and takes no options.");
            }
        }
        else if (options is not null)
        {
            kind = "choice";
            PageParts.CheckOptions(options, name, problems);
        }
        else if (type == typeof(string))
        {
            kind = multiline ? "textarea" : "text";
        }
        else if (PageParts.IsNumber(type))
        {
            kind = currency is null ? "number" : "money";
        }
        else if (type == typeof(DateOnly))
        {
            kind = "date";
        }
        else if (type == typeof(bool))
        {
            kind = "boolean";
        }
        else
        {
            kind = "text";
            problems.Add($"field '{name}' is a {type.Name}, which has no input; use string, a number, DateOnly, bool, give options, or FormInput.User() for a user id.");
        }

        if (multiline && kind != "textarea")
        {
            problems.Add($"field '{name}' is multiline, which applies to text only.");
        }

        if (maxLength is not null && kind is not ("text" or "textarea"))
        {
            problems.Add($"field '{name}' has maxLength, which applies to text only.");
        }
        else if (maxLength is < 1)
        {
            problems.Add($"field '{name}' has a maxLength below 1.");
        }

        if ((min is not null || max is not null) && kind is not ("number" or "money"))
        {
            problems.Add($"field '{name}' has min or max, which apply to numbers only.");
        }
        else if (min > max)
        {
            problems.Add($"field '{name}' has min ({min}) greater than max ({max}).");
        }

        if (currency is not null && kind != "money")
        {
            problems.Add($"field '{name}' has a currency, which applies to numbers only.");
        }
        else if (currency is not null && !PageParts.IsCurrency(currency))
        {
            problems.Add($"field '{name}' needs a three-letter currency such as EUR, not '{currency}'.");
        }

        object? start = defaultValue is null ? null : PageParts.DefaultValue(defaultValue, kind, type, name, options, maxLength, min, max, problems);

        fields.Add(new AdminPageFormField(
            selected.Key,
            label ?? string.Empty,
            kind,
            required ?? selected.Required,
            maxLength,
            min,
            max,
            PageParts.Options(options),
            description,
            currency,
            start,
            input?.Permission));
        return this;
    }

    /// <summary>Sets the page opened after saving.</summary>
    /// <param name="routeTemplate">For example <c>/orders/{id}</c>; placeholders may name fields of the response.</param>
    /// <returns>The same builder.</returns>
    public FormPageBuilder<TInput> AfterSave(string routeTemplate)
    {
        afterSave = routeTemplate;
        return this;
    }

    /// <inheritdoc />
    public AdminPageDefinition Build()
    {
        List<string> all = [.. problems];
        PageParts.CheckTitle(title, all);
        if (submit is null)
        {
            all.Add("it has no Submit(method, endpoint).");
        }

        if (fields.Count == 0)
        {
            all.Add("a form needs at least one field.");
        }

        // A default only starts a new form; one that loads its values ignores it.
        List<AdminPageFormField> inputs = load is null ? [.. fields] : [.. fields.Select(f => f with { DefaultValue = null })];

        return new AdminPageDefinition(id, route, title, permission, "form")
        {
            Form = new AdminPageForm(load, submit ?? new AdminPageSubmit(string.Empty, string.Empty), inputs, afterSave),
            Fields = PageProperties.NamesOf(typeof(TInput)),
            Problems = all,
        };
    }
}

/// <summary>A built related list with what startup needs to check it.</summary>
internal sealed record SectionParts(AdminPageSectionList List, IReadOnlySet<string> Fields, IReadOnlyList<string> Problems);

/// <summary>A property chosen by an expression.</summary>
internal sealed record SelectedProperty(PropertyInfo Property, string Key)
{
    public string Name => Property.Name;

    /// <summary>The property type without <see cref="Nullable{T}"/>.</summary>
    public Type Type => Nullable.GetUnderlyingType(Property.PropertyType) ?? Property.PropertyType;

    /// <summary>Non-nullable properties are required in a form; a yes/no input always has a value.</summary>
    public bool Required =>
        Type != typeof(bool)
        && (Property.PropertyType.IsValueType
            ? Nullable.GetUnderlyingType(Property.PropertyType) is null
            : new NullabilityInfoContext().Create(Property).ReadState == NullabilityState.NotNull);
}

/// <summary>The columns, filters and sort of a list page or a section.</summary>
internal sealed class ListParts<TRow>
{
    public string? Endpoint { get; set; }

    public List<AdminPageColumn> Columns { get; } = [];

    public List<AdminPageFilter> Filters { get; } = [];

    public AdminPageSearch? Search { get; set; }

    public AdminPageSort? Sort { get; private set; }

    public string? RowLink { get; set; }

    public List<string> Problems { get; } = [];

    public void Column<TValue>(Expression<Func<TRow, TValue>> property, string label, ValueFormat? format, bool sortable)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (PageParts.Select(property, typeof(TRow), Problems) is { } selected)
        {
            PageParts.CheckLabel(label, selected.Name, Problems);
            PageParts.CheckDuplicate(Columns.Select(c => c.Key), selected.Key, "column", Problems);
            Columns.Add(new AdminPageColumn(selected.Key, label ?? string.Empty, sortable, PageParts.Format(selected, format, typeof(TRow), Problems)));
        }
    }

    public void Filter<TValue>(Expression<Func<TRow, TValue>> property, string label, IReadOnlyList<Choice>? options)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (PageParts.Select(property, typeof(TRow), Problems) is not { } selected)
        {
            return;
        }

        PageParts.CheckLabel(label, selected.Name, Problems);
        PageParts.CheckDuplicate(Filters.Select(f => f.Key), selected.Key, "filter", Problems);

        Type type = selected.Type;
        string kind = "choice";
        if (type == typeof(bool))
        {
            kind = "boolean";
        }
        else if (type == typeof(DateOnly) || type == typeof(DateTimeOffset))
        {
            kind = "dateRange";
        }
        else if (type != typeof(string) && !type.IsEnum)
        {
            Problems.Add($"filter '{selected.Name}' is a {type.Name}; filters work on string or enum (with options), bool, DateOnly and DateTimeOffset.");
        }
        else if (options is null)
        {
            Problems.Add($"filter '{selected.Name}' is a choice without options.");
        }

        if (options is not null)
        {
            if (kind == "choice")
            {
                PageParts.CheckOptions(options, selected.Name, Problems);
            }
            else
            {
                Problems.Add($"filter '{selected.Name}' is a {kind} filter and takes no options.");
            }
        }

        Filters.Add(new AdminPageFilter(selected.Key, label ?? string.Empty, kind, PageParts.Options(options)));
    }

    public void DefaultSort<TValue>(Expression<Func<TRow, TValue>> property, bool descending)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (PageParts.Select(property, typeof(TRow), Problems) is { } selected)
        {
            Sort = new AdminPageSort(selected.Key, descending ? "desc" : "asc");
        }
    }

    public void CheckComplete(List<string> problems, string what)
    {
        if (string.IsNullOrWhiteSpace(Endpoint))
        {
            problems.Add($"{what} has no From(endpoint).");
        }

        if (Columns.Count == 0)
        {
            problems.Add($"{what} needs at least one column.");
        }
    }
}

/// <summary>Checks shared by the builders.</summary>
internal static class PageParts
{
    private static readonly HashSet<Type> Numbers =
    [
        typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint),
        typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal),
    ];

    private static readonly HashSet<Type> OtherScalars =
    [
        typeof(string), typeof(char), typeof(bool), typeof(Guid), typeof(DateOnly), typeof(TimeOnly),
        typeof(DateTime), typeof(DateTimeOffset), typeof(TimeSpan), typeof(Uri),
    ];

    public static bool IsNumber(Type type) => Numbers.Contains(type);

    public static bool IsCurrency(string currency) => currency.Length == 3 && currency.All(char.IsAsciiLetter);

    public static SelectedProperty? Select(LambdaExpression expression, Type owner, List<string> problems)
    {
        PropertyInfo? property = PageProperties.Of(expression);
        if (property is null)
        {
            problems.Add($"'{expression}' must select a property of {owner.Name} directly; nested properties are not allowed.");
            return null;
        }

        if (!PageProperties.IsSerialized(property))
        {
            problems.Add($"property '{property.Name}' is [JsonIgnore]d, so the endpoint never returns it.");
            return null;
        }

        return new SelectedProperty(property, PageProperties.JsonName(property));
    }

    public static void CheckTitle(string title, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            problems.Add("the title is empty.");
        }
    }

    public static void CheckLabel(string label, string property, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            problems.Add($"'{property}' has an empty label.");
        }
    }

    public static void CheckDuplicate(IEnumerable<string> keys, string key, string what, List<string> problems)
    {
        if (keys.Contains(key, StringComparer.Ordinal))
        {
            problems.Add($"the {what} '{key}' is declared twice.");
        }
    }

    public static void CheckOptions(IReadOnlyList<Choice> options, string property, List<string> problems)
    {
        if (options.Count == 0)
        {
            problems.Add($"'{property}' is a choice without options.");
        }
        else if (options.Any(o => o is null || string.IsNullOrWhiteSpace(o.Value))
            || options.Select(o => o.Value).Distinct(StringComparer.Ordinal).Count() != options.Count)
        {
            problems.Add($"the options of '{property}' must be non-empty and distinct.");
        }
        else if (options.Any(o => string.IsNullOrWhiteSpace(o.Label)))
        {
            problems.Add($"every option of '{property}' needs a label.");
        }
    }

    public static IReadOnlyList<AdminPageOption>? Options(IReadOnlyList<Choice>? options) =>
        options is null ? null : [.. options.Select(o => new AdminPageOption(o?.Value ?? string.Empty, o?.Label ?? string.Empty))];

    /// <summary>The default value as it goes into the manifest, or <see langword="null"/> with a problem when it does not fit.</summary>
    public static object? DefaultValue(
        object value,
        string kind,
        Type type,
        string property,
        IReadOnlyList<Choice>? options,
        int? maxLength,
        decimal? min,
        decimal? max,
        List<string> problems)
    {
        switch (kind)
        {
            case "text" or "textarea" when value is string text:
                if (text.Length > maxLength)
                {
                    problems.Add($"the default value of '{property}' is longer than its maxLength.");
                }

                return text;

            case "number" or "money" when IsNumber(value.GetType()) && ToDecimal(value, type) is { } number:
                if (number < min || number > max)
                {
                    problems.Add($"the default value of '{property}' is outside its min and max.");
                }

                return number;

            case "date" when value is DateOnly date:
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            case "boolean" when value is bool flag:
                return flag;

            case "choice" when value is string || IsNumber(value.GetType()):
                string chosen = Convert.ToString(value, CultureInfo.InvariantCulture)!;
                if (options is not null && !options.Any(o => string.Equals(o?.Value, chosen, StringComparison.Ordinal)))
                {
                    problems.Add($"the default value '{chosen}' of '{property}' is not one of its options.");
                }

                return chosen;

            case "user":
                problems.Add($"field '{property}' is a user input and takes no default value.");
                return null;

            default:
                problems.Add($"the default value of '{property}' is a {value.GetType().Name} that does not fit a {kind} input of a {type.Name} property.");
                return null;
        }
    }

    /// <summary>The number as a decimal, or <see langword="null"/> when the property type cannot hold it exactly.</summary>
    private static decimal? ToDecimal(object value, Type target)
    {
        try
        {
            decimal number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            object converted = Convert.ChangeType(number, target, CultureInfo.InvariantCulture);
            return Convert.ToDecimal(converted, CultureInfo.InvariantCulture) == number ? number : null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    public static AdminPageFormat Format(SelectedProperty selected, ValueFormat? format, Type owner, List<string> problems)
    {
        Type type = selected.Type;
        ValueFormat chosen = format ?? DefaultFormat(type);
        bool scalar = type.IsEnum || IsNumber(type) || OtherScalars.Contains(type);
        bool fits = chosen.Kind switch
        {
            "text" or "link" => scalar,
            "number" or "money" => IsNumber(type),
            "date" => type == typeof(DateOnly) || type == typeof(DateTime) || type == typeof(DateTimeOffset),
            "dateTime" => type == typeof(DateTime) || type == typeof(DateTimeOffset),
            "yesNo" => type == typeof(bool),
            "badge" => type == typeof(string) || type.IsEnum,
            "template" => scalar,
            "user" => type == typeof(string) || type == typeof(Guid),
            _ => false,
        };

        if (!fits)
        {
            problems.Add($"the format '{chosen.Kind}' does not fit '{selected.Name}', which is a {type.Name}.");
        }

        if (chosen.Decimals is < 0 or > 20)
        {
            problems.Add($"'{selected.Name}' needs 0 to 20 decimals.");
        }

        if (chosen.Kind == "money" && (chosen.Currency is null || !IsCurrency(chosen.Currency)))
        {
            problems.Add($"'{selected.Name}' needs a three-letter currency such as EUR, not '{chosen.Currency}'.");
        }

        if (chosen.Badges is { } badges)
        {
            if (badges.Count == 0
                || badges.Any(b => string.IsNullOrWhiteSpace(b.Value) || !Enum.IsDefined(b.Tone))
                || badges.Select(b => b.Value).Distinct(StringComparer.Ordinal).Count() != badges.Count)
            {
                problems.Add($"the badge of '{selected.Name}' needs distinct, non-empty values with a defined tone.");
            }
            else if (badges.Any(b => string.IsNullOrWhiteSpace(b.Label)))
            {
                problems.Add($"every badge value of '{selected.Name}' needs a label.");
            }
        }

        if (chosen.Kind == "template" && string.IsNullOrWhiteSpace(chosen.TextTemplate))
        {
            problems.Add($"the template of '{selected.Name}' is empty.");
        }

        if (chosen.LabelKey is { } labelKey && !PageProperties.NamesOf(owner).Contains(labelKey))
        {
            problems.Add($"the user label '{labelKey}' of '{selected.Name}' is not a property of {owner.Name}.");
        }

        return chosen.ToManifest();
    }

    private static ValueFormat DefaultFormat(Type type)
    {
        if (type == typeof(bool))
        {
            return ValueFormat.YesNo();
        }

        if (type == typeof(DateOnly))
        {
            return ValueFormat.Date();
        }

        if (type == typeof(DateTime) || type == typeof(DateTimeOffset))
        {
            return ValueFormat.DateTime();
        }

        return IsNumber(type) ? ValueFormat.Number() : ValueFormat.Text();
    }
}
