using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Atya.Admin.Settings;

internal static class SettingEndpoints
{
    internal const int DefaultPageSize = 20;
    internal const int MaxPageSize = 100;
    internal const string Conflict = "Someone else changed this setting. Reload and try again.";

    internal static async Task<IResult> ListAsync(
        SettingsDbContext db,
        IAdminManifest manifest,
        ClaimsPrincipal principal,
        IAdminPermissionService permissions,
        CancellationToken cancellationToken)
    {
        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        Dictionary<string, SettingValueRow> rows = await db.Values.AsNoTracking().ToDictionaryAsync(r => r.Key, StringComparer.Ordinal, cancellationToken).ConfigureAwait(false);

        List<string> moduleOrder = manifest.Modules.Select(m => m.Id).ToList();
        List<SettingResponse> items = manifest.Settings
            .OrderBy(s => moduleOrder.IndexOf(s.ModuleId))
            .ThenBy(s => s.Definition.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Definition.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(s => ToResponse(s, manifest, rows.GetValueOrDefault(s.Definition.Key), granted))
            .ToList();

        return Results.Ok(items);
    }

    internal static async Task<IResult> GetAsync(
        string key,
        SettingsDbContext db,
        IAdminManifest manifest,
        ClaimsPrincipal principal,
        IAdminPermissionService permissions,
        CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        SettingValueRow? row = await db.Values.AsNoTracking().FirstOrDefaultAsync(r => r.Key == key, cancellationToken).ConfigureAwait(false);
        return Results.Ok(ToResponse(info, manifest, row, granted));
    }

    internal static async Task<IResult> SaveAsync(
        string key,
        SaveSettingRequest request,
        SettingsDbContext db,
        IAdminManifest manifest,
        ClaimsPrincipal principal,
        IAdminPermissionService permissions,
        UserManager<AdminUser> users,
        DatabaseAdminSettings cache,
        IAdminAuditContext audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        audit.Target("setting", key, info.Definition.DisplayName);

        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        if (!MayChange(info.Definition, granted))
        {
            return Forbidden();
        }

        if (request.Version is null)
        {
            return Invalid("version", "Enter the version you saw.");
        }

        SettingValidation check = SettingValues.Validate(info.Definition, ToInput(request.Value));
        if (!check.IsValid)
        {
            return Invalid("value", check.Error!);
        }

        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Forbidden();
        }

        SettingValueRow? row = await db.Values.FirstOrDefaultAsync(r => r.Key == key, cancellationToken).ConfigureAwait(false);
        if ((row?.Version ?? 0) != request.Version)
        {
            return ConflictResult();
        }

        object? current = EffectiveValue(info.Definition, row);
        if (Equals(current, check.Value))
        {
            return Results.Ok(ToResponse(info, manifest, row, granted));
        }

        string newJson = SettingJson.ToJson(check.Value);
        DateTimeOffset now = time.GetUtcNow();
        string? oldJson = row?.Value;

        if (row is null)
        {
            row = new SettingValueRow { Key = key, Version = 1 };
            db.Values.Add(row);
        }
        else
        {
            row.Version++;
        }

        row.Value = newJson;
        row.UpdatedAt = now;
        row.UpdatedById = caller.Id;
        row.UpdatedByEmail = caller.Email ?? string.Empty;
        db.Changes.Add(new SettingChangeRow
        {
            Key = key,
            OldValue = oldJson,
            NewValue = newJson,
            ChangedAt = now,
            ChangedById = caller.Id,
            ChangedByEmail = caller.Email ?? string.Empty,
        });

        if (await TrySaveAsync(db, cache, cancellationToken).ConfigureAwait(false) is { } failed)
        {
            return failed;
        }

        audit.Change("value", current, check.Value);
        return Results.Ok(ToResponse(info, manifest, row, granted));
    }

    internal static async Task<IResult> ResetAsync(
        string key,
        ResetSettingRequest request,
        SettingsDbContext db,
        IAdminManifest manifest,
        ClaimsPrincipal principal,
        IAdminPermissionService permissions,
        UserManager<AdminUser> users,
        DatabaseAdminSettings cache,
        IAdminAuditContext audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        audit.Target("setting", key, info.Definition.DisplayName);

        IReadOnlySet<string> granted = await permissions.GetGrantedAsync(principal).ConfigureAwait(false);
        if (!MayChange(info.Definition, granted))
        {
            return Forbidden();
        }

        if (request.Version is null)
        {
            return Invalid("version", "Enter the version you saw.");
        }

        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Forbidden();
        }

        SettingValueRow? row = await db.Values.FirstOrDefaultAsync(r => r.Key == key, cancellationToken).ConfigureAwait(false);
        if ((row?.Version ?? 0) != request.Version)
        {
            return ConflictResult();
        }

        if (row is null)
        {
            return Results.Ok(ToResponse(info, manifest, null, granted));
        }

        object? before = EffectiveValue(info.Definition, row);
        db.Values.Remove(row);
        db.Changes.Add(new SettingChangeRow
        {
            Key = key,
            OldValue = row.Value,
            NewValue = null,
            ChangedAt = time.GetUtcNow(),
            ChangedById = caller.Id,
            ChangedByEmail = caller.Email ?? string.Empty,
        });

        if (await TrySaveAsync(db, cache, cancellationToken).ConfigureAwait(false) is { } failed)
        {
            return failed;
        }

        audit.Change("value", before, info.Definition.DefaultValue);
        audit.Note("Reset to the default value");
        return Results.Ok(ToResponse(info, manifest, null, granted));
    }

    internal static async Task<IResult> HistoryAsync(
        string key,
        SettingsDbContext db,
        IAdminManifest manifest,
        CancellationToken cancellationToken,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        if (Find(manifest, key) is null)
        {
            return NotFound();
        }

        if (page < 1)
        {
            return Invalid("page", "Page must be at least 1.");
        }

        if (pageSize < 1)
        {
            return Invalid("pageSize", "Page size must be at least 1.");
        }

        if (pageSize > MaxPageSize)
        {
            return Invalid("pageSize", $"Page size must be at most {MaxPageSize}.");
        }

        IQueryable<SettingChangeRow> query = db.Changes.AsNoTracking().Where(c => c.Key == key);
        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<SettingChangeRow> rows = await query
            .OrderByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<SettingChangeResponse> items = rows
            .Select(c => new SettingChangeResponse(c.ChangedAt, c.ChangedByEmail, SettingJson.ToPlain(c.OldValue), SettingJson.ToPlain(c.NewValue)))
            .ToList();
        int totalPages = (int)Math.Ceiling(total / (double)pageSize);
        return Results.Ok(new SettingHistoryResponse(items, page, pageSize, total, totalPages));
    }

    private static async Task<IResult?> TrySaveAsync(SettingsDbContext db, DatabaseAdminSettings cache, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConflictResult();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ConflictResult(); // someone saved the first value at the same moment
        }

        cache.Invalidate();
        return null;
    }

    private static AdminSettingInfo? Find(IAdminManifest manifest, string key) =>
        manifest.Settings.FirstOrDefault(s => string.Equals(s.Definition.Key, key, StringComparison.Ordinal));

    private static bool MayChange(SettingDefinition definition, IReadOnlySet<string> granted) =>
        granted.Contains(SettingsModule.WritePermission) && (definition.Permission is null || granted.Contains(definition.Permission));

    private static object? EffectiveValue(SettingDefinition definition, SettingValueRow? row) =>
        row is not null && SettingJson.TryRead(definition, row.Value, out object? stored) ? stored : definition.DefaultValue;

    private static SettingResponse ToResponse(AdminSettingInfo info, IAdminManifest manifest, SettingValueRow? row, IReadOnlySet<string> granted)
    {
        SettingDefinition d = info.Definition;
        bool hasValue = row is not null; // a stored value that no longer fits the type is shown as the default but keeps its version
        string moduleName = manifest.Modules.FirstOrDefault(m => m.Id == info.ModuleId)?.DisplayName ?? info.ModuleId;
        return new SettingResponse(
            d.Key,
            info.ModuleId,
            moduleName,
            d.Group,
            d.DisplayName,
            d.Description,
            d.Type.ToString().ToLowerInvariant(),
            d.Required,
            d.EffectiveMaxLength,
            d.Type == SettingType.Integer ? d.Min : null,
            d.Type == SettingType.Integer ? d.Max : null,
            d.Type == SettingType.Choice ? d.Options : null,
            d.DefaultValue,
            EffectiveValue(d, row),
            !hasValue,
            hasValue ? row!.Version : 0,
            hasValue ? row!.UpdatedAt : null,
            hasValue ? row!.UpdatedByEmail : null,
            MayChange(d, granted));
    }

    /// <summary>Turns the JSON body value into what <see cref="SettingValues.Validate"/> expects.</summary>
    private static object? ToInput(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.TryGetInt64(out long number) ? (object)number : value.GetDouble(), // (object): otherwise both branches become double
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Undefined or JsonValueKind.Null => null,
            _ => value.ToString(), // arrays and objects are never valid; the text makes every type refuse them
        };

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });

    private static IResult NotFound() =>
        Results.Problem(detail: "The setting does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");

    private static IResult Forbidden() =>
        Results.Problem(detail: "You do not have permission to change this setting.", statusCode: StatusCodes.Status403Forbidden, title: "Forbidden");

    private static IResult ConflictResult() =>
        Results.Problem(detail: Conflict, statusCode: StatusCodes.Status409Conflict, title: "Conflict");
}
