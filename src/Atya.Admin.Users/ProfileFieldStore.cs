using System.Globalization;
using System.Text.Json;
using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;

namespace Atya.Admin.Users;

/// <summary>A profile field as returned by the API.</summary>
public sealed record ProfileFieldResponse(
    string Key,
    string Label,
    string Type,
    bool Required,
    string? Description,
    int? MaxLength,
    decimal? Min,
    decimal? Max,
    IReadOnlyList<string>? Options,
    IReadOnlyList<string> EditableBy,
    bool ShowInList,
    int Order);

/// <summary>Body of the profile PUT endpoints: only the keys sent change, <c>null</c> clears.</summary>
public sealed record SaveProfileRequest(Dictionary<string, JsonElement>? Values);

/// <summary>Result of <c>GET/PUT /api/admin/users/{id}/profile</c>.</summary>
public sealed record ProfileValuesResponse(IReadOnlyDictionary<string, object?> Values);

/// <summary>Result of <c>GET/PUT /api/admin/users/me/profile</c>.</summary>
public sealed record MyProfileResponse(IReadOnlyList<ProfileFieldResponse> Fields, IReadOnlyDictionary<string, object?> Values);

/// <summary>What a save changed, or why it was refused.</summary>
internal sealed record ProfileSaveResult(IReadOnlyDictionary<string, string[]> Errors, IReadOnlyList<(string Key, object? Old, object? New)> Changes)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Reads, validates, writes and filters custom profile values (see <see cref="ProfileFieldDefinition"/>).</summary>
internal sealed class ProfileFieldStore(ProfileDbContext db, IAdminManifest manifest, TimeProvider time)
{
    public const string UnknownField = "Unknown field.";
    public const string NotEditableHere = "This field can't be changed here.";

    public IReadOnlyList<ProfileFieldDefinition> Fields { get; } = manifest.ProfileFields.Select(f => f.Definition).ToList();

    public ProfileFieldDefinition? Find(string key) => Fields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));

    public IReadOnlyList<ProfileFieldDefinition> UserEditable => Fields.Where(f => f.EditableBy.HasFlag(ProfileFieldEditors.User)).ToList();

    public static ProfileFieldResponse ToResponse(ProfileFieldDefinition f)
    {
        var editors = new List<string>(2);
        if (f.EditableBy.HasFlag(ProfileFieldEditors.Admin))
        {
            editors.Add("admin");
        }

        if (f.EditableBy.HasFlag(ProfileFieldEditors.User))
        {
            editors.Add("user");
        }

        return new ProfileFieldResponse(
            f.Key,
            f.Label,
            f.Type.ToString().ToLowerInvariant(),
            f.Required,
            f.Description,
            f.EffectiveMaxLength,
            f.Min,
            f.Max,
            f.Options,
            editors,
            f.ShowInList,
            f.Order);
    }

    /// <summary>Gets the values of the declared fields (all, or only <paramref name="onlyKeys"/>); rows of undeclared keys are ignored.</summary>
    public async Task<Dictionary<string, object?>> GetAsync(Guid userId, IReadOnlyCollection<ProfileFieldDefinition>? only, CancellationToken cancellationToken)
    {
        IReadOnlyCollection<ProfileFieldDefinition> fields = only ?? Fields;
        string[] keys = fields.Select(f => f.Key).ToArray();
        List<ProfileValueRow> rows = keys.Length == 0
            ? []
            : await db.Values.AsNoTracking().Where(r => r.UserId == userId && keys.Contains(r.Key)).ToListAsync(cancellationToken).ConfigureAwait(false);
        return ToValues(fields, rows);
    }

    /// <summary>Gets the values of the ShowInList fields for a page of users.</summary>
    public async Task<Dictionary<Guid, Dictionary<string, object?>>> GetForListAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        List<ProfileFieldDefinition> fields = Fields.Where(f => f.ShowInList).ToList();
        string[] keys = fields.Select(f => f.Key).ToArray();
        List<ProfileValueRow> rows = keys.Length == 0 || userIds.Count == 0
            ? []
            : await db.Values.AsNoTracking().Where(r => userIds.Contains(r.UserId) && keys.Contains(r.Key)).ToListAsync(cancellationToken).ConfigureAwait(false);

        return userIds.ToDictionary(id => id, id => ToValues(fields, rows.Where(r => r.UserId == id).ToList()));
    }

    /// <summary>Validates and saves the given keys (partial; <c>null</c> clears). Nothing is saved when any key is invalid.</summary>
    public async Task<ProfileSaveResult> SaveAsync(
        Guid userId,
        Guid actorId,
        IReadOnlyDictionary<string, JsonElement> input,
        ProfileFieldEditors editor,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var parsed = new List<(ProfileFieldDefinition Field, object? Value)>();
        foreach ((string key, JsonElement raw) in input)
        {
            ProfileFieldDefinition? field = Find(key);
            if (field is null)
            {
                errors[key] = [UnknownField];
                continue;
            }

            if (!field.EditableBy.HasFlag(editor))
            {
                errors[key] = [NotEditableHere];
                continue;
            }

            (object? value, string? error) = Validate(field, raw);
            if (error is not null)
            {
                errors[key] = [error];
                continue;
            }

            parsed.Add((field, value));
        }

        if (errors.Count > 0)
        {
            return new ProfileSaveResult(errors, []);
        }

        string[] keys = parsed.Select(p => p.Field.Key).ToArray();
        Dictionary<string, ProfileValueRow> existing = await db.Values
            .Where(r => r.UserId == userId && keys.Contains(r.Key))
            .ToDictionaryAsync(r => r.Key, StringComparer.Ordinal, cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = time.GetUtcNow();
        var changes = new List<(string, object?, object?)>();
        foreach ((ProfileFieldDefinition field, object? value) in parsed)
        {
            existing.TryGetValue(field.Key, out ProfileValueRow? row);
            object? old = row is null ? null : ReadValue(field, row);
            if (Equals(old, value))
            {
                continue;
            }

            changes.Add((field.Key, Audit(old), Audit(value)));
            if (value is null)
            {
                if (row is not null)
                {
                    db.Values.Remove(row);
                }

                continue;
            }

            if (row is null)
            {
                row = new ProfileValueRow { UserId = userId, Key = field.Key };
                db.Values.Add(row);
            }

            row.TextValue = value as string;
            row.NumberValue = value as decimal?;
            row.DateValue = value as DateOnly?;
            row.BoolValue = value as bool?;
            row.UpdatedAt = now;
            row.UpdatedById = actorId;
        }

        if (changes.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return new ProfileSaveResult(errors, changes);
    }

    public async Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Values.Where(r => r.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Checks the <c>field</c>/<c>fieldValue</c> list filter. Returns the error key and text, or <see langword="null"/>.</summary>
    public (string Key, string Error)? ValidateFilter(string? field, string? fieldValue)
    {
        if (string.IsNullOrWhiteSpace(field))
        {
            return null;
        }

        ProfileFieldDefinition? definition = Find(field.Trim());
        if (definition is null || !definition.ShowInList)
        {
            return ("field", "Unknown field.");
        }

        if (string.IsNullOrWhiteSpace(fieldValue))
        {
            return null;
        }

        (_, string? error) = ParseFilterValue(definition, fieldValue.Trim());
        return error is null ? null : ("fieldValue", error);
    }

    /// <summary>Gets the ids of users whose value of <paramref name="field"/> matches. Call <see cref="ValidateFilter"/> first.</summary>
    public async Task<Guid[]?> MatchingUsersAsync(string? field, string? fieldValue, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(fieldValue))
        {
            return null;
        }

        ProfileFieldDefinition definition = Find(field.Trim())!;
        (object? value, _) = ParseFilterValue(definition, fieldValue.Trim());
        string key = definition.Key;
        IQueryable<ProfileValueRow> rows = db.Values.AsNoTracking().Where(r => r.Key == key);
        rows = definition.Type switch
        {
            ProfileFieldType.Text => ContainsText(rows, (string)value!),
            ProfileFieldType.Choice => rows.Where(r => r.TextValue == (string)value!),
            ProfileFieldType.Number => rows.Where(r => r.NumberValue == (decimal)value!),
            ProfileFieldType.Date => rows.Where(r => r.DateValue == (DateOnly)value!),
            _ => rows.Where(r => r.BoolValue == (bool)value!),
        };

        return await rows.Select(r => r.UserId).ToArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private static IQueryable<ProfileValueRow> ContainsText(IQueryable<ProfileValueRow> rows, string text)
    {
        string pattern = "%" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
        return rows.Where(r => EF.Functions.ILike(r.TextValue!, pattern, "\\"));
    }

    private static (object? Value, string? Error) ParseFilterValue(ProfileFieldDefinition field, string text) =>
        field.Type switch
        {
            ProfileFieldType.Text or ProfileFieldType.Choice => (text, null),
            ProfileFieldType.Number => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number)
                ? (number, null)
                : (null, $"{field.Label} must be a number."),
            ProfileFieldType.Date => TryDate(text, out DateOnly date) ? (date, null) : (null, $"{field.Label} must be a date."),
            _ => bool.TryParse(text, out bool flag) ? (flag, null) : (null, $"{field.Label} must be true or false."),
        };

    private static bool TryDate(string text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static Dictionary<string, object?> ToValues(IReadOnlyCollection<ProfileFieldDefinition> fields, IReadOnlyCollection<ProfileValueRow> rows)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (ProfileFieldDefinition field in fields)
        {
            ProfileValueRow? row = rows.FirstOrDefault(r => string.Equals(r.Key, field.Key, StringComparison.Ordinal));
            if (row is not null && ReadValue(field, row) is { } value)
            {
                values[field.Key] = Audit(value);
            }
        }

        return values;
    }

    private static object? ReadValue(ProfileFieldDefinition field, ProfileValueRow row) =>
        field.Type switch
        {
            ProfileFieldType.Text or ProfileFieldType.Choice => row.TextValue,
            ProfileFieldType.Number => row.NumberValue,
            ProfileFieldType.Date => row.DateValue,
            _ => row.BoolValue,
        };

    /// <summary>The JSON/audit form of a value: dates as <c>yyyy-MM-dd</c>.</summary>
    private static object? Audit(object? value) =>
        value is DateOnly date ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : value;

    private static (object? Value, string? Error) Validate(ProfileFieldDefinition field, JsonElement raw)
    {
        string label = field.Label;
        bool isNull = raw.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
        string required = $"{label} is required.";

        switch (field.Type)
        {
            case ProfileFieldType.Text:
            {
                if (isNull || (raw.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(raw.GetString())))
                {
                    return field.Required ? (null, required) : (null, null);
                }

                if (raw.ValueKind != JsonValueKind.String)
                {
                    return (null, $"{label} must be text.");
                }

                string text = raw.GetString()!.Trim();
                int max = field.EffectiveMaxLength!.Value;
                return text.Length > max ? (null, $"{label} must be at most {max} characters.") : (text, null);
            }

            case ProfileFieldType.Choice:
            {
                if (isNull || (raw.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(raw.GetString())))
                {
                    return field.Required ? (null, required) : (null, null);
                }

                string? text = raw.ValueKind == JsonValueKind.String ? raw.GetString()!.Trim() : null;
                return text is not null && field.Options!.Contains(text, StringComparer.Ordinal)
                    ? (text, null)
                    : (null, $"{label} must be one of the listed options.");
            }

            case ProfileFieldType.Number:
            {
                if (isNull)
                {
                    return field.Required ? (null, required) : (null, null);
                }

                if (raw.ValueKind != JsonValueKind.Number || !raw.TryGetDecimal(out decimal number))
                {
                    return (null, $"{label} must be a number.");
                }

                if ((field.Min is { } min && number < min) || (field.Max is { } max && number > max))
                {
                    return (null, RangeMessage(label, field.Min, field.Max));
                }

                return (number, null);
            }

            case ProfileFieldType.Date:
            {
                if (isNull || (raw.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(raw.GetString())))
                {
                    return field.Required ? (null, required) : (null, null);
                }

                return raw.ValueKind == JsonValueKind.String && TryDate(raw.GetString()!.Trim(), out DateOnly date)
                    ? (date, null)
                    : (null, $"{label} must be a date.");
            }

            default:
            {
                if (isNull)
                {
                    return field.Required ? (null, required) : (null, null);
                }

                return raw.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? (raw.GetBoolean(), null)
                    : (null, $"{label} must be true or false.");
            }
        }
    }

    private static string RangeMessage(string label, decimal? min, decimal? max) =>
        (min, max) switch
        {
            ({ } lo, { } hi) => string.Create(CultureInfo.InvariantCulture, $"{label} must be between {lo} and {hi}."),
            ({ } lo, null) => string.Create(CultureInfo.InvariantCulture, $"{label} must be at least {lo}."),
            (null, { } hi) => string.Create(CultureInfo.InvariantCulture, $"{label} must be at most {hi}."),
            _ => $"{label} must be a number.",
        };
}
