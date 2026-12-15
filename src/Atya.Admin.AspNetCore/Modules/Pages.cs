using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Atya.Admin.Modules;

/// <summary>The colour of a badge value.</summary>
public enum Tone
{
    /// <summary>No particular meaning.</summary>
    Neutral,

    /// <summary>Informational.</summary>
    Info,

    /// <summary>Good.</summary>
    Success,

    /// <summary>Needs attention.</summary>
    Warning,

    /// <summary>Bad.</summary>
    Danger,
}

/// <summary>What the admin UI does after a successful page action.</summary>
public sealed class AfterAction
{
    private AfterAction(string? route) => Route = route;

    /// <summary>Reload the page (the default).</summary>
    public static AfterAction Reload { get; } = new(null);

    /// <summary>Gets the route to open, or <see langword="null"/> to reload.</summary>
    public string? Route { get; }

    /// <summary>Open another admin page.</summary>
    /// <param name="route">UI route template, for example <c>/orders</c>.</param>
    /// <returns>The action.</returns>
    public static AfterAction GoTo(string route)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(route);
        return new AfterAction(route);
    }
}

/// <summary>A value of a choice or badge and the text shown for it. The value is what is sent and stored.</summary>
/// <param name="Value">The value in the API.</param>
/// <param name="Label">The text the user sees.</param>
public sealed record Choice(string Value, string Label)
{
    /// <summary>A value shown as it is.</summary>
    /// <param name="value">The value, also used as the label.</param>
    public static implicit operator Choice(string value) => FromString(value);

    /// <summary>A value with its own label.</summary>
    /// <param name="pair">The value and the label.</param>
    public static implicit operator Choice((string Value, string Label) pair) => FromValueTuple(pair);

    /// <summary>A value shown as it is.</summary>
    /// <param name="value">The value, also used as the label.</param>
    /// <returns>The choice.</returns>
    public static Choice FromString(string value) => new(value, value);

    /// <summary>A value with its own label.</summary>
    /// <param name="pair">The value and the label.</param>
    /// <returns>The choice.</returns>
    public static Choice FromValueTuple((string Value, string Label) pair) => new(pair.Value, pair.Label);
}

/// <summary>
/// Creates the options of a choice filter or field. A literal list also works:
/// <c>["open", "closed"]</c> or <c>[("open", "Open"), ("closed", "Closed")]</c>.
/// </summary>
public static class Choices
{
    /// <summary>Values with their labels.</summary>
    /// <param name="choices">Value and label pairs.</param>
    /// <returns>The options.</returns>
    public static IReadOnlyList<Choice> Of(params (string Value, string Label)[] choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return [.. choices.Select(Choice.FromValueTuple)];
    }

    /// <summary>Values shown as they are.</summary>
    /// <param name="values">The values, for example a list the module already has.</param>
    /// <returns>The options.</returns>
    public static IReadOnlyList<Choice> Of(IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return [.. values.Select(Choice.FromString)];
    }
}

/// <summary>A special input of a form field, for <see cref="FormPageBuilder{TInput}.Field"/>.</summary>
public sealed class FormInput
{
    private FormInput(string? permission) => Permission = permission;

    internal string? Permission { get; }

    /// <summary>
    /// A user picker for a <see cref="Guid"/> user id: the user types and picks from <c>GET users/lookup</c> (enabled users only).
    /// </summary>
    /// <param name="permission">Only offer users who hold this declared permission; <see langword="null"/> for every enabled user.</param>
    /// <returns>The input.</returns>
    public static FormInput User(string? permission = null) => new(permission);
}

/// <summary>How a value is shown on a declared page. Every value is shown as text, never as HTML.</summary>
public sealed class ValueFormat
{
    private ValueFormat(string kind) => Kind = kind;

    internal string Kind { get; }

    internal int? Decimals { get; private init; }

    internal string? Currency { get; private init; }

    internal IReadOnlyList<(string Value, string Label, Tone Tone)>? Badges { get; private init; }

    internal string? TextTemplate { get; private init; }

    internal string? Route { get; private init; }

    internal string? LabelKey { get; private init; }

    /// <summary>The value as it is (default for strings).</summary>
    /// <returns>The format.</returns>
    public static ValueFormat Text() => new("text");

    /// <summary>A number (default for integers and decimals).</summary>
    /// <param name="decimals">Fraction digits (0 to 20); <see langword="null"/> for the browser's default.</param>
    /// <returns>The format.</returns>
    public static ValueFormat Number(int? decimals = null) => new("number") { Decimals = decimals };

    /// <summary>An amount of money.</summary>
    /// <param name="currency">Three-letter currency code, for example <c>EUR</c>.</param>
    /// <returns>The format.</returns>
    public static ValueFormat Money(string currency) => new("money") { Currency = currency };

    /// <summary>A calendar date (default for <see cref="DateOnly"/>).</summary>
    /// <returns>The format.</returns>
    public static ValueFormat Date() => new("date");

    /// <summary>Date and time (default for <see cref="DateTimeOffset"/> and <see cref="System.DateTime"/>).</summary>
    /// <returns>The format.</returns>
    public static ValueFormat DateTime() => new("dateTime");

    /// <summary>Yes or no (default for <see cref="bool"/>).</summary>
    /// <returns>The format.</returns>
    public static ValueFormat YesNo() => new("yesNo");

    /// <summary>A coloured badge showing the value as it is; values that are not listed are shown neutral.</summary>
    /// <param name="tones">The colour of each value.</param>
    /// <returns>The format.</returns>
    public static ValueFormat Badge(params (string Value, Tone Tone)[] tones)
    {
        ArgumentNullException.ThrowIfNull(tones);
        return new("badge") { Badges = [.. tones.Select(t => (t.Value, t.Value, t.Tone))] };
    }

    /// <summary>A coloured badge showing a label for each value; values that are not listed are shown neutral, as they are.</summary>
    /// <param name="badges">The value, label and colour of each badge.</param>
    /// <returns>The format.</returns>
    public static ValueFormat Badge(params (string Value, string Label, Tone Tone)[] badges)
    {
        ArgumentNullException.ThrowIfNull(badges);
        return new("badge") { Badges = [.. badges] };
    }

    /// <summary>
    /// Text built from properties of the row or object, for example <c>HD-{number}</c>.
    /// Placeholders name route parameters or JSON properties and are checked at startup; sorting uses the column's own property.
    /// </summary>
    /// <param name="template">The text with <c>{name}</c> placeholders.</param>
    /// <returns>The format.</returns>
    public static ValueFormat Template(string template) => new("template") { TextTemplate = template };

    /// <summary>The value as the text of a link to another admin page.</summary>
    /// <param name="routeTemplate">UI route template, for example <c>/orders/{id}</c>.</param>
    /// <returns>The format.</returns>
    public static ValueFormat Link(string routeTemplate) => new("link") { Route = routeTemplate };

    /// <summary>A user id, linked to the user page and labelled with the id.</summary>
    /// <returns>The format.</returns>
    public static ValueFormat User() => new("user");

    /// <summary>A user id, linked to the user page and labelled with another property of the row or object.</summary>
    /// <typeparam name="T">The row or object type.</typeparam>
    /// <param name="labelExpr">The property that holds the label, for example <c>(OrderRow o) =&gt; o.OwnerName</c>.</param>
    /// <returns>The format.</returns>
    public static ValueFormat User<T>(Expression<Func<T, string?>> labelExpr)
    {
        ArgumentNullException.ThrowIfNull(labelExpr);
        PropertyInfo property = PageProperties.Of(labelExpr)
            ?? throw new AdminConfigurationException(AdminErrorIds.InvalidPageDefinition, $"The user label '{labelExpr}' must select a property of {typeof(T).Name} directly; nested properties are not allowed.");
        return new("user") { LabelKey = PageProperties.JsonName(property) };
    }

    internal AdminPageFormat ToManifest()
    {
        Dictionary<string, string>? tones = null;
        List<AdminPageOption>? options = null;
        if (Badges is not null)
        {
            tones = new Dictionary<string, string>(StringComparer.Ordinal);
            options = [];
            foreach ((string value, string label, Tone tone) in Badges)
            {
                tones[value ?? string.Empty] = JsonNamingPolicy.CamelCase.ConvertName(tone.ToString());
                options.Add(new AdminPageOption(value ?? string.Empty, label ?? string.Empty));
            }
        }

        return new AdminPageFormat(Kind, Decimals, Currency, tones, Route, LabelKey, options, TextTemplate);
    }
}

/// <summary>Reads properties out of the builders' expressions.</summary>
internal static class PageProperties
{
    /// <summary>The property selected by <c>o =&gt; o.Name</c>, or <see langword="null"/> for anything else.</summary>
    public static PropertyInfo? Of(LambdaExpression expression) =>
        expression.Body is MemberExpression { Member: PropertyInfo property } member && member.Expression == expression.Parameters[0]
            ? property
            : null;

    public static string JsonName(PropertyInfo property) =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    public static bool IsSerialized(PropertyInfo property) =>
        property.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always };

    /// <summary>The JSON names of every public property, the fields a placeholder may name.</summary>
    public static IReadOnlySet<string> NamesOf(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0 && IsSerialized(p))
            .Select(JsonName)
            .ToHashSet(StringComparer.Ordinal);
}

/// <summary>A declared list, detail or form page. Build one with <see cref="AdminPage"/>.</summary>
public sealed class AdminPageDefinition
{
    internal AdminPageDefinition(string id, string route, string title, string permission, string type)
    {
        Id = id;
        Route = route;
        Title = title;
        Permission = permission;
        Type = type;
    }

    /// <summary>Gets the unique page id <c>{moduleId}.{name}</c>.</summary>
    public string Id { get; }

    /// <summary>Gets the UI route template.</summary>
    public string Route { get; }

    /// <summary>Gets the title; a detail title may use <c>{field}</c>.</summary>
    public string Title { get; }

    /// <summary>Gets the permission needed to open the page.</summary>
    public string Permission { get; }

    /// <summary>Gets <c>list</c>, <c>detail</c> or <c>form</c>.</summary>
    public string Type { get; }

    /// <summary>Gets the list, when <see cref="Type"/> is <c>list</c>. Endpoints are relative to the module's API group.</summary>
    public AdminPageList? List { get; internal init; }

    /// <summary>Gets the detail view, when <see cref="Type"/> is <c>detail</c>. Endpoints are relative to the module's API group.</summary>
    public AdminPageDetail? Detail { get; internal init; }

    /// <summary>Gets the form, when <see cref="Type"/> is <c>form</c>. Endpoints are relative to the module's API group.</summary>
    public AdminPageForm? Form { get; internal init; }

    /// <summary>Gets what the builders already found wrong (ADM0021).</summary>
    internal IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>Gets the JSON property names of the list row, detail object or form input.</summary>
    internal IReadOnlySet<string> Fields { get; init; } = new HashSet<string>();

    /// <summary>Gets the JSON property names of each detail section's row, in section order.</summary>
    internal IReadOnlyList<IReadOnlySet<string>> SectionFields { get; init; } = [];
}

/// <summary>A declared page together with the module that declared it.</summary>
/// <param name="ModuleId">The declaring module id.</param>
/// <param name="Definition">The definition.</param>
public sealed record AdminPageInfo(string ModuleId, AdminPageDefinition Definition);
