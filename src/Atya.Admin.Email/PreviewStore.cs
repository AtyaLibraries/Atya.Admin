using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Email;

/// <summary>
/// Rendered preview documents, kept in <c>email.template_previews</c> for five minutes and only for the user who asked,
/// so the preview frame may load from a different server than the one that rendered it.
/// </summary>
internal sealed class PreviewStore(IServiceScopeFactory scopeFactory, TimeProvider time)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    internal const int MaxPerUser = 20;

    /// <summary>Stores a document for a user, deleting expired documents and all but the user's newest ones.</summary>
    /// <param name="userId">Who asked.</param>
    /// <param name="html">The rendered HTML document.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>An unguessable id.</returns>
    public async Task<string> AddAsync(Guid userId, string html, CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        var row = new TemplatePreviewRow
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            UserId = userId,
            Html = html,
            ExpiresAt = now + Lifetime,
        };

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        await db.Previews.Where(p => p.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        db.Previews.Add(row);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // After the insert, so that two servers adding at once still end at the limit.
        await db.Previews
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.ExpiresAt)
            .ThenByDescending(p => p.Id)
            .Skip(MaxPerUser)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
        return row.Id;
    }

    /// <summary>Gets a document, or <see langword="null"/> when it is unknown, expired or belongs to someone else.</summary>
    /// <param name="previewId">The id.</param>
    /// <param name="userId">Who asks.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The HTML document.</returns>
    public async Task<string?> GetAsync(string previewId, Guid userId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        return await db.Previews
            .Where(p => p.Id == previewId && p.UserId == userId && p.ExpiresAt > now)
            .Select(p => p.Html)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
