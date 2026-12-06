using System.Globalization;

namespace Atya.Admin.Modules;

/// <summary>The kind of value a setting holds.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "The names describe what administrators edit and are part of the public contract.")]
public enum SettingType
{
    /// <summary>A single-line text value (default maximum length 200).</summary>
    String,

    /// <summary>A multi-line text value (default maximum length 2000).</summary>
    Text,

    /// <summary>A whole number (<see cref="long"/>).</summary>
    Integer,

    /// <summary>A true/false switch.</summary>
    Boolean,

    /// <summary>One of a fixed list of values.</summary>
    Choice,
}

/// <summary>
/// A setting a module declares with <see cref="IAdminContributions.Setting"/>. Administrators change it on the Settings page;
/// code reads it with <see cref="IAdminSettings"/>. Never declare secrets: use configuration, user secrets or a vault.
/// </summary>
/// <param name="Key">Unique key <c>{moduleId}.{group}.{name}</c> in lowercase dot/kebab segments, for example <c>users.list.default-page-size</c>.</param>
/// <param name="DisplayName">Label on the Settings page.</param>
/// <param name="Type">The kind of value.</param>
/// <param name="DefaultValue"><see cref="string"/> for String/Text/Choice, <see cref="long"/> for Integer, <see cref="bool"/> for Boolean; <see langword="null"/> only when not <paramref name="Required"/>.</param>
/// <param name="Description">Help text shown under the label.</param>
/// <param name="Group">Heading inside the module's section on the page.</param>
/// <param name="Required">Whether an empty value is refused.</param>
/// <param name="MaxLength">String/Text: maximum length (default 200 for String, 2000 for Text).</param>
/// <param name="Min">Integer: smallest allowed value.</param>
/// <param name="Max">Integer: largest allowed value.</param>
/// <param name="Options">Choice: the allowed values.</param>
/// <param name="Permission">Extra permission needed to change this setting (on top of <c>settings.write</c>); must be declared by a module.</param>
public sealed record SettingDefinition(
    string Key,
    string DisplayName,
    SettingType Type,
    object? DefaultValue,
    string? Description = null,
    string Group = "General",
    bool Required = true,
    int? MaxLength = null,
    long? Min = null,
    long? Max = null,
    IReadOnlyList<string>? Options = null,
    string? Permission = null)
{
    /// <summary>Gets the maximum length that applies to a String/Text setting; <see langword="null"/> for other types.</summary>
    public int? EffectiveMaxLength => Type switch
    {
        SettingType.String => MaxLength ?? 200,
        SettingType.Text => MaxLength ?? 2000,
        _ => null,
    };
}

/// <summary>A declared setting together with the module that declared it.</summary>
/// <param name="ModuleId">The declaring module id.</param>
/// <param name="Definition">The definition.</param>
public sealed record AdminSettingInfo(string ModuleId, SettingDefinition Definition);

/// <summary>
/// Reads setting values. The stored value is returned, or the default when none is stored.
/// </summary>
public interface IAdminSettings
{
    /// <summary>Gets the effective value of a setting.</summary>
    /// <typeparam name="T"><see cref="string"/>, <see cref="long"/>, <see cref="int"/> or <see cref="bool"/> (nullable for optional settings).</typeparam>
    /// <param name="key">The setting key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The value.</returns>
    /// <exception cref="KeyNotFoundException">No module declares <paramref name="key"/>.</exception>
    ValueTask<T> GetAsync<T>(string key, CancellationToken cancellationToken = default);
}

/// <summary>The outcome of checking a value against a setting definition.</summary>
/// <param name="Value">The normalized value (trimmed text; <see langword="null"/> for an empty optional value).</param>
/// <param name="Error">What is wrong, or <see langword="null"/> when the value is valid.</param>
public readonly record struct SettingValidation(object? Value, string? Error)
{
    /// <summary>Gets a value indicating whether the value is valid.</summary>
    public bool IsValid => Error is null;
}

/// <summary>Validation and conversion shared by the platform and the Settings module.</summary>
public static class SettingValues
{
    /// <summary>
    /// Checks <paramref name="input"/> against <paramref name="definition"/>. Text is trimmed; an empty optional String/Text becomes <see langword="null"/>.
    /// </summary>
    /// <param name="definition">The setting.</param>
    /// <param name="input">A <see cref="string"/>, whole number, <see cref="bool"/> or <see langword="null"/>; anything else is invalid for every type.</param>
    /// <returns>The normalized value or the error text.</returns>
    public static SettingValidation Validate(SettingDefinition definition, object? input)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return definition.Type switch
        {
            SettingType.String or SettingType.Text => ValidateText(definition, input),
            SettingType.Integer => ValidateInteger(definition, input),
            SettingType.Boolean => ValidateBoolean(definition, input),
            SettingType.Choice => ValidateChoice(definition, input),
            _ => new SettingValidation(null, "Enter a value."),
        };
    }

    /// <summary>Converts a setting value to the type a caller asked for.</summary>
    /// <typeparam name="T">The requested type.</typeparam>
    /// <param name="key">The setting key (for the error message).</param>
    /// <param name="value">The effective value.</param>
    /// <returns>The converted value.</returns>
    public static T Convert<T>(string key, object? value)
    {
        if (value is null)
        {
            return default!;
        }

        if (value is T same)
        {
            return same;
        }

        Type target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        try
        {
            return (T)System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException)
        {
            throw new InvalidCastException($"Setting '{key}' holds a {value.GetType().Name}, which cannot be read as {typeof(T).Name}.", exception);
        }
    }

    private static SettingValidation ValidateText(SettingDefinition definition, object? input)
    {
        if (input is null)
        {
            return definition.Required ? new SettingValidation(null, "Enter a value.") : new SettingValidation(null, null);
        }

        if (input is not string text)
        {
            return new SettingValidation(null, "Enter a value.");
        }

        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return definition.Required ? new SettingValidation(null, "Enter a value.") : new SettingValidation(null, null);
        }

        int max = definition.EffectiveMaxLength ?? int.MaxValue;
        return trimmed.Length > max
            ? new SettingValidation(null, $"Must be at most {max} characters.")
            : new SettingValidation(trimmed, null);
    }

    private static SettingValidation ValidateInteger(SettingDefinition definition, object? input)
    {
        if (input is null)
        {
            return definition.Required ? new SettingValidation(null, "Enter a value.") : new SettingValidation(null, null);
        }

        if (input is not (long or int or short or byte))
        {
            return new SettingValidation(null, "Must be a whole number.");
        }

        long number = System.Convert.ToInt64(input, CultureInfo.InvariantCulture);
        if (definition.Min is { } min && number < min)
        {
            return new SettingValidation(null, $"Must be at least {min}.");
        }

        if (definition.Max is { } max && number > max)
        {
            return new SettingValidation(null, $"Must be at most {max}.");
        }

        return new SettingValidation(number, null);
    }

    private static SettingValidation ValidateBoolean(SettingDefinition definition, object? input) =>
        input switch
        {
            null => definition.Required ? new SettingValidation(null, "Enter a value.") : new SettingValidation(null, null),
            bool flag => new SettingValidation(flag, null),
            _ => new SettingValidation(null, "Must be true or false."),
        };

    private static SettingValidation ValidateChoice(SettingDefinition definition, object? input)
    {
        string options = string.Join(", ", definition.Options ?? []);
        if (input is null)
        {
            return definition.Required ? new SettingValidation(null, "Enter a value.") : new SettingValidation(null, null);
        }

        if (input is not string text)
        {
            return new SettingValidation(null, $"Choose one of: {options}.");
        }

        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return definition.Required ? new SettingValidation(null, "Enter a value.") : new SettingValidation(null, null);
        }

        return definition.Options?.Contains(trimmed, StringComparer.Ordinal) == true
            ? new SettingValidation(trimmed, null)
            : new SettingValidation(null, $"Choose one of: {options}.");
    }
}

/// <summary>Default <see cref="IAdminSettings"/>: always returns the declared defaults. The Settings module replaces it.</summary>
internal sealed class DefaultAdminSettings(IAdminManifest manifest) : IAdminSettings
{
    public ValueTask<T> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        AdminSettingInfo? info = manifest.Settings.FirstOrDefault(s => string.Equals(s.Definition.Key, key, StringComparison.Ordinal));
        return info is null
            ? throw new KeyNotFoundException($"No module declares the setting '{key}'.")
            : ValueTask.FromResult(SettingValues.Convert<T>(key, info.Definition.DefaultValue));
    }
}
