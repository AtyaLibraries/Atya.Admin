namespace Atya.Admin.Modules;

/// <summary>The kind of value a custom profile field holds.</summary>
public enum ProfileFieldType
{
    /// <summary>Single-line text (default maximum length 200).</summary>
    Text,

    /// <summary>A decimal number.</summary>
    Number,

    /// <summary>A calendar date (<c>yyyy-MM-dd</c>).</summary>
    Date,

    /// <summary>A true/false value.</summary>
    Boolean,

    /// <summary>One of a fixed list of values.</summary>
    Choice,
}

/// <summary>Who may edit a profile field.</summary>
[Flags]
public enum ProfileFieldEditors
{
    /// <summary>Administrators with <c>users.write</c>.</summary>
    Admin = 1,

    /// <summary>The user on My account.</summary>
    User = 2,

    /// <summary>Both administrators and the user.</summary>
    AdminAndUser = Admin | User,
}

/// <summary>
/// A custom user profile field a module declares with <see cref="IAdminContributions.ProfileField"/>.
/// Never declare secrets: the values are stored unencrypted and written to the audit log.
/// </summary>
/// <param name="Key">Unique key <c>{moduleId}.{name}</c> in lowercase dot/kebab segments, for example <c>demo.department</c>.</param>
/// <param name="Label">Label shown next to the input.</param>
/// <param name="Type">The kind of value.</param>
/// <param name="Required">Whether an empty value is refused.</param>
/// <param name="Description">Help text.</param>
/// <param name="MaxLength">Text: maximum length (default 200, allowed 1..2000).</param>
/// <param name="Min">Number: smallest allowed value.</param>
/// <param name="Max">Number: largest allowed value.</param>
/// <param name="Options">Choice: 1..100 distinct non-empty values of at most 100 characters.</param>
/// <param name="EditableBy">Who may change the value.</param>
/// <param name="ShowInList">Whether the Users list shows a column and a filter for the field.</param>
/// <param name="Order">Sort order (ascending).</param>
public sealed record ProfileFieldDefinition(
    string Key,
    string Label,
    ProfileFieldType Type,
    bool Required = false,
    string? Description = null,
    int? MaxLength = null,
    decimal? Min = null,
    decimal? Max = null,
    IReadOnlyList<string>? Options = null,
    ProfileFieldEditors EditableBy = ProfileFieldEditors.Admin,
    bool ShowInList = false,
    int Order = 0)
{
    /// <summary>Gets the maximum length that applies to a Text field; <see langword="null"/> for other types.</summary>
    public int? EffectiveMaxLength => Type == ProfileFieldType.Text ? MaxLength ?? 200 : null;
}

/// <summary>A declared profile field together with the module that declared it.</summary>
/// <param name="ModuleId">The declaring module id.</param>
/// <param name="Definition">The definition.</param>
public sealed record AdminProfileFieldInfo(string ModuleId, ProfileFieldDefinition Definition);
