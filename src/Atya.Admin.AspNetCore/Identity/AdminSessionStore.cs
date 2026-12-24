using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Identity;

/// <summary>
/// One sign-in of a user (table <c>identity.sessions</c>). The cookie carries the id in the <c>atya.session-id</c> claim;
/// ending a session sets <see cref="RevokedAt"/>, and the cookie handler rejects the next request.
/// </summary>
internal sealed class AdminSessionRecord
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public string SecurityStamp { get; set; } = string.Empty;

    public string? Ip { get; set; }

    public string? UserAgent { get; set; }

    public string SignInMethod { get; set; } = AdminSessionStore.Password;

    public bool RememberMe { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevokedReason { get; set; }
}

/// <summary>A session as shown to its owner or an administrator.</summary>
/// <param name="Id">The session id.</param>
/// <param name="CreatedAt">When the user signed in.</param>
/// <param name="LastSeenAt">When the session was last used (at most a minute behind).</param>
/// <param name="ExpiresAt">When the absolute lifetime ends the session.</param>
/// <param name="Ip">The IP address of the sign-in.</param>
/// <param name="Browser">A readable browser and system, for example "Chrome on Windows".</param>
/// <param name="UserAgent">The raw user agent of the sign-in.</param>
/// <param name="SignInMethod"><c>password</c>, <c>two-factor</c>, <c>recovery-code</c> or <c>passkey</c>.</param>
/// <param name="RememberMe">Whether the cookie persists.</param>
/// <param name="IsCurrent">Whether this is the caller's own current session.</param>
public sealed record AdminSessionResponse(
    Guid Id,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset ExpiresAt,
    string? Ip,
    string Browser,
    string? UserAgent,
    string SignInMethod,
    bool RememberMe,
    bool IsCurrent);

/// <summary>
/// Creates, checks, lists and ends session records. The cookie handler and the account and user endpoints use it.
/// </summary>
internal sealed class AdminSessionStore(AdminIdentityDbContext db, TimeProvider time, IOptions<AdminOptions> options)
{
    public const string Password = "password";
    public const string TwoFactor = "two-factor";
    public const string RecoveryCode = "recovery-code";
    public const string Passkey = "passkey";

    public const string SignedOut = "signed-out";
    public const string Revoked = "revoked";
    public const string RevokedOthers = "revoked-others";
    public const string RevokedAll = "revoked-all";

    /// <summary>The key in <c>HttpContext.Items</c> that names the sign-in method when the claims cannot.</summary>
    public const string MethodItem = "atya.sign-in-method";

    internal const int MaxIpLength = 64;
    internal const int MaxUserAgentLength = 512;

    /// <summary><c>last_seen_at</c> is written at most this often per session.</summary>
    internal static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private AdminSecurityOptions Security => options.Value.Security;

    /// <summary>Records a new sign-in.</summary>
    /// <returns>The new session id.</returns>
    public async Task<Guid> CreateAsync(
        AdminUser user,
        DateTimeOffset signedInAt,
        HttpContext? context,
        string method,
        bool rememberMe,
        CancellationToken cancellationToken = default)
    {
        string? ip = context?.Connection.RemoteIpAddress?.ToString();
        string? userAgent = context?.Request.Headers.UserAgent.ToString();
        var record = new AdminSessionRecord
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            CreatedAt = signedInAt,
            // Not signedInAt: that is cut to whole seconds, which leaves sign-ins of the same second in no defined order.
            LastSeenAt = time.GetUtcNow(),
            ExpiresAt = signedInAt.AddHours(Math.Max(1, Security.AbsoluteSessionHours)),
            SecurityStamp = user.SecurityStamp ?? string.Empty,
            Ip = ip is null ? null : Truncate(ip, MaxIpLength),
            UserAgent = string.IsNullOrEmpty(userAgent) ? null : Truncate(userAgent, MaxUserAgentLength),
            SignInMethod = method,
            RememberMe = rememberMe,
        };
        db.Set<AdminSessionRecord>().Add(record);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.Entry(record).State = EntityState.Detached;
        return record.Id;
    }

    /// <summary>Keeps a session alive across a security stamp change (password change, two-factor setup).</summary>
    public Task UpdateStampAsync(Guid sessionId, Guid userId, string? securityStamp, CancellationToken cancellationToken = default)
    {
        string stamp = securityStamp ?? string.Empty;
        return db.Set<AdminSessionRecord>()
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.SecurityStamp, stamp), cancellationToken);
    }

    /// <summary>
    /// The per-request check: the record exists, belongs to the user, is not revoked and not expired.
    /// Also moves <c>last_seen_at</c> forward when it is at least a minute old.
    /// </summary>
    public async Task<bool> ValidateAndTouchAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
    {
        var row = await db.Set<AdminSessionRecord>()
            .AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => new { s.UserId, s.RevokedAt, s.ExpiresAt, s.LastSeenAt })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = time.GetUtcNow();
        if (row is null || row.UserId != userId || row.RevokedAt is not null || row.ExpiresAt <= now)
        {
            return false;
        }

        if (now - row.LastSeenAt >= TouchInterval)
        {
            DateTimeOffset seen = row.LastSeenAt;
            await db.Set<AdminSessionRecord>()
                .Where(s => s.Id == sessionId && s.LastSeenAt == seen)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastSeenAt, now), cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>The user's active sessions: the current one first, then the most recently used.</summary>
    public async Task<IReadOnlyList<AdminSessionResponse>> ListActiveAsync(Guid userId, Guid? currentSessionId, CancellationToken cancellationToken = default)
    {
        List<AdminSessionRecord> rows = await ActiveFor(userId).AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows
            .Select(r => ToResponse(r, r.Id == currentSessionId))
            .OrderByDescending(s => s.IsCurrent)
            .ThenByDescending(s => s.LastSeenAt)
            .ToList();
    }

    /// <summary>The user's active session with this id, or <see langword="null"/> when it is unknown, inactive or someone else's.</summary>
    public Task<AdminSessionRecord?> FindActiveAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken = default) =>
        ActiveFor(userId).AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);

    /// <summary>Ends one session.</summary>
    public Task RevokeAsync(Guid sessionId, string reason, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = time.GetUtcNow();
        return db.Set<AdminSessionRecord>()
            .Where(s => s.Id == sessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now).SetProperty(s => s.RevokedReason, reason), cancellationToken);
    }

    /// <summary>Ends every session of the user except <paramref name="keepSessionId"/>.</summary>
    public Task RevokeOthersAsync(Guid userId, Guid? keepSessionId, string reason, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = time.GetUtcNow();
        return db.Set<AdminSessionRecord>()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != keepSessionId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now).SetProperty(s => s.RevokedReason, reason), cancellationToken);
    }

    /// <summary>Ends every session of the user.</summary>
    public Task RevokeAllAsync(Guid userId, string reason, CancellationToken cancellationToken = default) =>
        RevokeOthersAsync(userId, keepSessionId: null, reason, cancellationToken);

    /// <summary>Deletes records that were revoked or expired longer ago than the retention period.</summary>
    /// <returns>How many records were deleted.</returns>
    internal Task<int> CleanupAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset cutoff = time.GetUtcNow().AddDays(-Math.Max(1, Security.SessionRetentionDays));
        return db.Set<AdminSessionRecord>()
            .Where(s => (s.RevokedAt != null && s.RevokedAt < cutoff) || s.ExpiresAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>Reads the session id from the cookie principal.</summary>
    public static Guid? GetSessionId(System.Security.Claims.ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirst(AdminSession.SessionIdClaim)?.Value, out Guid id) ? id : null;

    private IQueryable<AdminSessionRecord> ActiveFor(Guid userId)
    {
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset idleCutoff = now.AddMinutes(-Math.Max(1, Security.IdleTimeoutMinutes));
        return from s in db.Set<AdminSessionRecord>()
               join u in db.Users on s.UserId equals u.Id
               where s.UserId == userId
                   && s.RevokedAt == null
                   && s.ExpiresAt > now
                   && s.LastSeenAt > idleCutoff
                   && s.SecurityStamp == u.SecurityStamp
               select s;
    }

    private static AdminSessionResponse ToResponse(AdminSessionRecord r, bool isCurrent) =>
        new(r.Id, r.CreatedAt, r.LastSeenAt, r.ExpiresAt, r.Ip, AdminUserAgent.Describe(r.UserAgent), r.UserAgent, r.SignInMethod, r.RememberMe, isCurrent);

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    internal static string FormatNote(AdminSessionRecord session) =>
        string.Create(CultureInfo.InvariantCulture, $"Ended the session of {AdminUserAgent.Describe(session.UserAgent)} ({session.Ip ?? "unknown IP"})");
}
