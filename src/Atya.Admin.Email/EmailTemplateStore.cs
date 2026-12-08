using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Email;

/// <summary>
/// The customised templates, cached in memory. Rendering asks it for the effective template (the override when one exists, else the declared default);
/// every save and reset drops the cache. Single instance, like the Settings cache.
/// </summary>
internal sealed class EmailTemplateStore(IServiceScopeFactory scopeFactory) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private Dictionary<string, TemplateOverrideRow>? cached;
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
        if (Volatile.Read(ref cached) is { } hit)
        {
            return hit;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref cached) is { } again)
            {
                return again;
            }

            int before = Volatile.Read(ref generation);
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
            Dictionary<string, TemplateOverrideRow> loaded = await db.Overrides.AsNoTracking()
                .ToDictionaryAsync(row => row.Key, StringComparer.Ordinal, cancellationToken)
                .ConfigureAwait(false);

            // A write during the load invalidated the cache: use what we read, but do not keep it.
            if (before == Volatile.Read(ref generation))
            {
                Volatile.Write(ref cached, loaded);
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
}

/// <summary>Rendered preview documents, held in memory for five minutes and only for the user who asked.</summary>
internal sealed class PreviewStore(TimeProvider time)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    internal const int MaxPerUser = 20;

    private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);

    /// <summary>Stores a document for a user.</summary>
    /// <param name="userId">Who asked.</param>
    /// <param name="html">The rendered HTML document.</param>
    /// <returns>An unguessable id.</returns>
    public string Add(string userId, string html)
    {
        DateTimeOffset now = time.GetUtcNow();
        foreach ((string id, Entry entry) in entries.Where(e => e.Value.ExpiresAt <= now).ToList())
        {
            entries.TryRemove(id, out _);
        }

        foreach ((string id, _) in entries.Where(e => e.Value.UserId == userId).OrderByDescending(e => e.Value.ExpiresAt).Skip(MaxPerUser - 1).ToList())
        {
            entries.TryRemove(id, out _);
        }

        string previewId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        entries[previewId] = new Entry(userId, html, now + Lifetime);
        return previewId;
    }

    /// <summary>Gets a document, or <see langword="null"/> when it is unknown, expired or belongs to someone else.</summary>
    /// <param name="previewId">The id.</param>
    /// <param name="userId">Who asks.</param>
    /// <returns>The HTML document.</returns>
    public string? Get(string previewId, string userId) =>
        entries.TryGetValue(previewId, out Entry? entry) && entry.UserId == userId && entry.ExpiresAt > time.GetUtcNow() ? entry.Html : null;

    private sealed record Entry(string UserId, string Html, DateTimeOffset ExpiresAt);
}
