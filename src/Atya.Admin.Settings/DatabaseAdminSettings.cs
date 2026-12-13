using System.Text.Json;
using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Settings;

/// <summary>JSON conversion of setting values (stored as jsonb).</summary>
internal static class SettingJson
{
    public static string ToJson(object? value) => JsonSerializer.Serialize(value);

    /// <summary>Reads a stored value according to the setting's type. Returns false when it no longer fits (the type was changed).</summary>
    public static bool TryRead(SettingDefinition definition, string? json, out object? value)
    {
        value = null;
        if (json is null)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement element = document.RootElement;
            if (element.ValueKind == JsonValueKind.Null)
            {
                return !definition.Required;
            }

            switch (definition.Type)
            {
                case SettingType.String or SettingType.Text or SettingType.Choice when element.ValueKind == JsonValueKind.String:
                    value = element.GetString();
                    return true;
                case SettingType.Integer when element.TryGetInt64(out long number):
                    value = number;
                    return true;
                case SettingType.Boolean when element.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    value = element.GetBoolean();
                    return true;
                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Reads any stored JSON as a plain value for the API (history shows values whatever the current type).</summary>
    public static object? ToPlain(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement element = document.RootElement;
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out long number) ? (object)number : element.GetDouble(), // (object): otherwise both branches become double
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }
}

/// <summary>
/// Database-backed <see cref="IAdminSettings"/>. Stored values are cached in memory. A write drops this server's cache at once;
/// other servers read the values again once their cache is older than <c>Admin:CacheRefreshSeconds</c>.
/// </summary>
internal sealed class DatabaseAdminSettings(IAdminManifest manifest, IServiceScopeFactory scopeFactory, IOptions<AdminOptions> options, TimeProvider time) : IAdminSettings, IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private Snapshot? stored;
    private int generation;

    public async ValueTask<T> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        AdminSettingInfo info = manifest.Settings.FirstOrDefault(s => string.Equals(s.Definition.Key, key, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"No module declares the setting '{key}'.");

        Dictionary<string, string> values = await LoadAsync(cancellationToken).ConfigureAwait(false);
        object? value = info.Definition.DefaultValue;
        if (values.TryGetValue(key, out string? json) && SettingJson.TryRead(info.Definition, json, out object? parsed))
        {
            value = parsed;
        }

        return SettingValues.Convert<T>(key, value);
    }

    /// <summary>Drops the cache; the next read loads from the database.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref generation);
        Volatile.Write(ref stored, null);
    }

    public void Dispose() => gate.Dispose();

    private async Task<Dictionary<string, string>> LoadAsync(CancellationToken cancellationToken)
    {
        var refresh = TimeSpan.FromSeconds(options.Value.CacheRefreshSeconds);
        if (refresh <= TimeSpan.Zero)
        {
            return await QueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (Fresh(refresh) is { } cached)
        {
            return cached;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Fresh(refresh) is { } again)
            {
                return again;
            }

            int before = Volatile.Read(ref generation);

            // Taken before the read, so that a value is never counted as newer than it is.
            DateTimeOffset loadedAt = time.GetUtcNow();
            Dictionary<string, string> loaded = await QueryAsync(cancellationToken).ConfigureAwait(false);

            // A write during the load invalidated the cache: use what we read, but do not keep it.
            if (before == Volatile.Read(ref generation))
            {
                Volatile.Write(ref stored, new Snapshot(loaded, loadedAt));
            }

            return loaded;
        }
        finally
        {
            gate.Release();
        }
    }

    private Dictionary<string, string>? Fresh(TimeSpan refresh) =>
        Volatile.Read(ref stored) is { } snapshot && time.GetUtcNow() - snapshot.LoadedAt < refresh ? snapshot.Values : null;

    private async Task<Dictionary<string, string>> QueryAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        SettingsDbContext db = scope.ServiceProvider.GetRequiredService<SettingsDbContext>();
        return await db.Values.AsNoTracking()
            .ToDictionaryAsync(row => row.Key, row => row.Value, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record Snapshot(Dictionary<string, string> Values, DateTimeOffset LoadedAt);
}
