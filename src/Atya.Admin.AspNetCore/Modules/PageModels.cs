using System.Text.Json.Serialization;

namespace Atya.Admin.Modules;

// The "pages" part of GET /api/admin/manifest. Every property is written, also when null,
// so a host that configures "ignore nulls" does not change the shape the admin UI reads.

/// <summary>A page as the admin UI receives it.</summary>
/// <param name="Id">Page id.</param>
/// <param name="ModuleId">The declaring module.</param>
/// <param name="Route">UI route template.</param>
/// <param name="Title">Title; a detail title may use <c>{field}</c>.</param>
/// <param name="Permission">Permission needed to open the page.</param>
/// <param name="Type"><c>list</c>, <c>detail</c> or <c>form</c>.</param>
/// <param name="List">The list, or <see langword="null"/>.</param>
/// <param name="Detail">The detail view, or <see langword="null"/>.</param>
/// <param name="Form">The form, or <see langword="null"/>.</param>
public sealed record AdminPageResponse(
    string Id,
    string ModuleId,
    string Route,
    string Title,
    string Permission,
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageList? List,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageDetail? Detail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageForm? Form);

/// <summary>A paged list.</summary>
/// <param name="Endpoint">The API path.</param>
/// <param name="Columns">The columns.</param>
/// <param name="Search">The search box, or <see langword="null"/>.</param>
/// <param name="Filters">The filters.</param>
/// <param name="DefaultSort">The initial sort, or <see langword="null"/> for the server's order.</param>
/// <param name="RowLink">Route template a row opens, or <see langword="null"/>.</param>
/// <param name="Create">The create button, or <see langword="null"/>.</param>
public sealed record AdminPageList(
    string Endpoint,
    IReadOnlyList<AdminPageColumn> Columns,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageSearch? Search,
    IReadOnlyList<AdminPageFilter> Filters,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageSort? DefaultSort,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? RowLink,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageCreate? Create);

/// <summary>A related list inside a detail page.</summary>
/// <param name="Endpoint">The API path template.</param>
/// <param name="Columns">The columns.</param>
/// <param name="Search">The search box, or <see langword="null"/>.</param>
/// <param name="Filters">The filters.</param>
/// <param name="DefaultSort">The initial sort, or <see langword="null"/>.</param>
/// <param name="RowLink">Route template a row opens, or <see langword="null"/>.</param>
/// <param name="Create">The create button, or <see langword="null"/>; its placeholders come from the parent object.</param>
public sealed record AdminPageSectionList(
    string Endpoint,
    IReadOnlyList<AdminPageColumn> Columns,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageSearch? Search,
    IReadOnlyList<AdminPageFilter> Filters,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageSort? DefaultSort,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? RowLink,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageCreate? Create);

/// <summary>A list column.</summary>
/// <param name="Key">JSON property name.</param>
/// <param name="Label">Heading.</param>
/// <param name="Sortable">Whether the user can sort by it.</param>
/// <param name="Format">How values are shown.</param>
public sealed record AdminPageColumn(string Key, string Label, bool Sortable, AdminPageFormat Format);

/// <summary>How a value is shown. Properties a kind does not use are <see langword="null"/>.</summary>
/// <param name="Kind"><c>text</c>, <c>number</c>, <c>money</c>, <c>date</c>, <c>dateTime</c>, <c>yesNo</c>, <c>badge</c>, <c>link</c>, <c>user</c> or <c>template</c>.</param>
/// <param name="Decimals">Number: fraction digits.</param>
/// <param name="Currency">Money: currency code.</param>
/// <param name="Tones">Badge: tone per value.</param>
/// <param name="Route">Link: route template.</param>
/// <param name="LabelKey">User: property holding the label.</param>
/// <param name="Options">Badge: the label of each value.</param>
/// <param name="Template">Template: the text with <c>{name}</c> placeholders.</param>
public sealed record AdminPageFormat(
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Decimals,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Currency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] IReadOnlyDictionary<string, string>? Tones,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Route,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LabelKey,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] IReadOnlyList<AdminPageOption>? Options,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Template);

/// <summary>A value and the text shown for it.</summary>
/// <param name="Value">The value in the API.</param>
/// <param name="Label">The text the user sees.</param>
public sealed record AdminPageOption(string Value, string Label);

/// <summary>The search box of a list.</summary>
/// <param name="Placeholder">Hint text, or <see langword="null"/>.</param>
public sealed record AdminPageSearch([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Placeholder);

/// <summary>A list filter.</summary>
/// <param name="Key">JSON property name and query parameter.</param>
/// <param name="Label">Label.</param>
/// <param name="Kind"><c>choice</c>, <c>boolean</c> or <c>dateRange</c>.</param>
/// <param name="Options">Choice: the values and their labels.</param>
public sealed record AdminPageFilter(
    string Key,
    string Label,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] IReadOnlyList<AdminPageOption>? Options);

/// <summary>The initial sort of a list.</summary>
/// <param name="Key">JSON property name.</param>
/// <param name="Dir"><c>asc</c> or <c>desc</c>.</param>
public sealed record AdminPageSort(string Key, string Dir);

/// <summary>The create button of a list.</summary>
/// <param name="Label">Button text.</param>
/// <param name="Route">UI route.</param>
/// <param name="Permission">Permission needed to see it.</param>
public sealed record AdminPageCreate(string Label, string Route, string Permission);

/// <summary>A detail view.</summary>
/// <param name="Endpoint">The API path template.</param>
/// <param name="Fields">The fields.</param>
/// <param name="Actions">The buttons.</param>
/// <param name="Edit">The edit button, or <see langword="null"/>.</param>
/// <param name="Sections">Related lists.</param>
/// <param name="Links">Buttons that open another page.</param>
public sealed record AdminPageDetail(
    string Endpoint,
    IReadOnlyList<AdminPageDetailField> Fields,
    IReadOnlyList<AdminPageAction> Actions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AdminPageEdit? Edit,
    IReadOnlyList<AdminPageSection> Sections,
    IReadOnlyList<AdminPageLink> Links);

/// <summary>A button of a detail view that opens another UI page.</summary>
/// <param name="Label">Button text.</param>
/// <param name="Route">UI route template.</param>
/// <param name="Permission">Permission needed to see it.</param>
/// <param name="VisibleWhen">A boolean property of the object that must be <see langword="true"/>, or <see langword="null"/>.</param>
public sealed record AdminPageLink(
    string Label,
    string Route,
    string Permission,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? VisibleWhen);

/// <summary>A field of a detail view.</summary>
/// <param name="Key">JSON property name.</param>
/// <param name="Label">Label.</param>
/// <param name="Format">How the value is shown.</param>
public sealed record AdminPageDetailField(string Key, string Label, AdminPageFormat Format);

/// <summary>A button that sends a request without a body.</summary>
/// <param name="Label">Button text.</param>
/// <param name="Method">HTTP method.</param>
/// <param name="Endpoint">The API path template.</param>
/// <param name="Permission">Permission needed to see it.</param>
/// <param name="Confirm">Question asked first, or <see langword="null"/>.</param>
/// <param name="Dangerous">Shown in the dangerous style.</param>
/// <param name="After">What happens on success.</param>
/// <param name="VisibleWhen">A boolean property of the object that must be <see langword="true"/>, or <see langword="null"/>.</param>
public sealed record AdminPageAction(
    string Label,
    string Method,
    string Endpoint,
    string Permission,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Confirm,
    bool Dangerous,
    AdminPageAfter After,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? VisibleWhen);

/// <summary>What happens after a successful action.</summary>
/// <param name="Kind"><c>reload</c> or <c>route</c>.</param>
/// <param name="Route">The route template (only for <c>route</c>).</param>
public sealed record AdminPageAfter(
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Route);

/// <summary>The edit button of a detail view.</summary>
/// <param name="Route">UI route template.</param>
/// <param name="Permission">Permission needed to see it.</param>
public sealed record AdminPageEdit(string Route, string Permission);

/// <summary>A titled related list of a detail view.</summary>
/// <param name="Title">Heading.</param>
/// <param name="List">The list.</param>
public sealed record AdminPageSection(string Title, AdminPageSectionList List);

/// <summary>A create or edit form.</summary>
/// <param name="Load">API path template that returns the current values, or <see langword="null"/>.</param>
/// <param name="Submit">Where the values are sent.</param>
/// <param name="Fields">The inputs.</param>
/// <param name="AfterSave">Route template opened after saving, or <see langword="null"/>.</param>
public sealed record AdminPageForm(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Load,
    AdminPageSubmit Submit,
    IReadOnlyList<AdminPageFormField> Fields,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? AfterSave);

/// <summary>Where a form sends its values.</summary>
/// <param name="Method"><c>POST</c> or <c>PUT</c>.</param>
/// <param name="Endpoint">The API path template.</param>
public sealed record AdminPageSubmit(string Method, string Endpoint);

/// <summary>A form input. Properties a kind does not use are <see langword="null"/>.</summary>
/// <param name="Key">JSON property name.</param>
/// <param name="Label">Label.</param>
/// <param name="Kind"><c>text</c>, <c>textarea</c>, <c>number</c>, <c>money</c>, <c>date</c>, <c>boolean</c>, <c>choice</c> or <c>user</c>.</param>
/// <param name="Required">Whether an empty value is refused.</param>
/// <param name="MaxLength">Text: maximum length.</param>
/// <param name="Min">Number: smallest value.</param>
/// <param name="Max">Number: largest value.</param>
/// <param name="Options">Choice: the values and their labels.</param>
/// <param name="Description">Help text.</param>
/// <param name="Currency">Money: currency code.</param>
/// <param name="DefaultValue">The starting value of a new form, or <see langword="null"/>.</param>
/// <param name="UserPermission">User: only users holding this permission are offered, or <see langword="null"/>.</param>
public sealed record AdminPageFormField(
    string Key,
    string Label,
    string Kind,
    bool Required,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? MaxLength,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] decimal? Min,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] decimal? Max,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] IReadOnlyList<AdminPageOption>? Options,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Currency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] object? DefaultValue,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? UserPermission);
