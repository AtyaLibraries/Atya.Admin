using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Email;

/// <summary>
/// The customised templates, cached in memory. Rendering asks it for the effective template (the override when one exists, else the declared default).
/// Every save and reset drops this server's cache at once; other servers read again once theirs is older than <c>Admin:CacheRefreshSeconds</c>,
/// like the Settings cache.
/// </summary>
internal sealed class EmailTemplateStore(IServiceScopeFactory scopeFactory, IOptions<AdminOptions> options, TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private Snapshot? cached;
    private int generation;

    /// <summary>Returns the customised content of a template, or the declared template itself when it is not customised.</summary>
    /// <param name="declared">The declared template.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The template to render.</returns>
    public async ValueTask<EmailTemplateDefinition> ResolveAsync(EmailTemplateDefinition declared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(declared);
        IReadOnlyDictionary<string, TemplateOverrideRow> overrides = await LoadAsync(cancellationToken).ConfigureAwait(false);
        return overrides.TryGetValue(declared.Key, out TemplateOverrideRow? row)
            ? declared with { Subject = row.Subject, Html = row.Html, Text = row.Text }
            : declared;
    }

    /// <summary>Gets every customisation by template key (including keys that are no longer declared).</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The overrides.</returns>
    public async ValueTask<IReadOnlyDictionary<string, TemplateOverrideRow>> LoadAsync(CancellationToken cancellationToken)
    {
        var refresh = TimeSpan.FromSeconds(options.Value.CacheRefreshSeconds);
        if (refresh <= TimeSpan.Zero)
        {
            return await QueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (Fresh(refresh) is { } hit)
        {
            return hit;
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
            Dictionary<string, TemplateOverrideRow> loaded = await QueryAsync(cancellationToken).ConfigureAwait(false);

            // A write during the load invalidated the cache: use what we read, but do not keep it.
            if (before == Volatile.Read(ref generation))
            {
                Volatile.Write(ref cached, new Snapshot(loaded, loadedAt));
            }

            return loaded;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Drops the cache; the next read loads from the database.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref generation);
        Volatile.Write(ref cached, null);
    }

    public void Dispose() => gate.Dispose();

    private Dictionary<string, TemplateOverrideRow>? Fresh(TimeSpan refresh) =>
        Volatile.Read(ref cached) is { } snapshot && time.GetUtcNow() - snapshot.LoadedAt < refresh ? snapshot.Overrides : null;

    private async Task<Dictionary<string, TemplateOverrideRow>> QueryAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        return await db.Overrides.AsNoTracking()
            .ToDictionaryAsync(row => row.Key, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record Snapshot(Dictionary<string, TemplateOverrideRow> Overrides, DateTimeOffset LoadedAt);
}
