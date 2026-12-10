using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Atya.Admin.Audit;

/// <summary>
/// <c>GET /sign-ins</c>: sign-ins and failed sign-ins per calendar day, and the most failed emails, aggregated in PostgreSQL.
/// A sign-in is a succeeded entry with an actor id of <c>auth.login</c>, <c>auth.login.two-factor</c>, <c>auth.login.passkey</c>
/// or <c>auth.invitation.accept</c> (which signs the user in). The password step of a two-factor sign-in has no actor id, so it does not count.
/// A failed sign-in is a 401 of the first three.
/// </summary>
internal static class SignInReport
{
    internal const int DefaultDays = 14;
    internal const int MaxDays = 30;
    internal const int TopFailedLimit = 5;

    private static readonly string[] SignInActions = ["auth.login", "auth.login.two-factor", "auth.login.passkey", "auth.invitation.accept"];
    private static readonly string[] FailedActions = ["auth.login", "auth.login.two-factor", "auth.login.passkey"];

    internal static async Task<IResult> GetAsync(
        AuditDbContext db,
        Atya.Admin.Modules.IAdminSettings settings,
        TimeProvider time,
        CancellationToken cancellationToken,
        int days = DefaultDays,
        string? timeZone = null)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (days is < 1 or > MaxDays)
        {
            errors["days"] = ["Days must be between 1 and 30."];
        }

        string zoneId = string.IsNullOrWhiteSpace(timeZone) ? "UTC" : timeZone.Trim();
        TimeZoneInfo? zone = FindZone(zoneId);
        if (zone is null)
        {
            errors["timeZone"] = ["Unknown time zone."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        DateTimeOffset now = time.GetUtcNow();
        long retentionDays = await settings.GetAsync<long>(AuditModule.RetentionDaysSetting, cancellationToken).ConfigureAwait(false);
        DateTimeOffset retentionCutoff = now.AddDays(-retentionDays);

        // Day boundaries are computed here (daylight saving included); the database only counts into the buckets.
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone!).DateTime);
        var dates = new List<DateOnly>(days);
        var bounds = new List<DateTime>(days + 1);
        for (int offset = days - 1; offset >= 0; offset--)
        {
            DateOnly date = today.AddDays(-offset);
            DateTime start = StartOfDay(zone!, date);
            DateTime end = StartOfDay(zone!, date.AddDays(1));
            if (end <= retentionCutoff.UtcDateTime)
            {
                continue; // older than the retention setting: left out instead of shown as zero
            }

            dates.Add(date);
            if (bounds.Count == 0)
            {
                bounds.Add(start);
            }

            bounds.Add(end);
        }

        if (dates.Count == 0)
        {
            return Results.Ok(new SignInsResponse(zoneId, [], []));
        }

        DateTime periodStart = bounds[0];
        DateTime periodEnd = bounds[^1];
        DateTime[] thresholds = [.. bounds];

        List<BucketRow> buckets = await db.Database.SqlQuery<BucketRow>($"""
            select width_bucket(occurred_at, {thresholds}::timestamptz[]) as "Bucket",
                   (count(*) filter (where outcome = 'succeeded' and actor_id is not null and action = any({SignInActions})))::int as "SignIns",
                   (count(*) filter (where status_code = 401 and action = any({FailedActions})))::int as "Failed"
            from audit.audit_entries
            where occurred_at >= {periodStart} and occurred_at < {periodEnd}
              and action = any({SignInActions})
            group by 1
            """).ToListAsync(cancellationToken).ConfigureAwait(false);

        var rows = new List<SignInDayResponse>(dates.Count);
        for (int i = 0; i < dates.Count; i++)
        {
            BucketRow? bucket = buckets.Find(b => b.Bucket == i + 1);
            rows.Add(new SignInDayResponse(dates[i].ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), bucket?.SignIns ?? 0, bucket?.Failed ?? 0));
        }

        DateTimeOffset from = new(periodStart, TimeSpan.Zero);
        DateTimeOffset to = new(periodEnd, TimeSpan.Zero);
        string[] failedActions = FailedActions;
#pragma warning disable CA1304, CA1311 // translated to SQL lower(); no .NET culture is involved
        var top = await db.Entries.AsNoTracking()
            .Where(e => failedActions.Contains(e.Action) && e.StatusCode == 401 && e.ActorEmail != null && e.ActorEmail != string.Empty
                && e.OccurredAt >= from && e.OccurredAt < to)
            .GroupBy(e => e.ActorEmail!.ToLower())
            .Select(g => new { Email = g.Key, Count = g.Count(), LastAt = g.Max(e => e.OccurredAt) })
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Email)
            .Take(TopFailedLimit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
#pragma warning restore CA1304, CA1311

        return Results.Ok(new SignInsResponse(zoneId, rows, top.Select(t => new FailedSignInResponse(t.Email, t.Count, t.LastAt)).ToList()));
    }

    private static TimeZoneInfo? FindZone(string id)
    {
        if (id.Length > 100)
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    /// <summary>The UTC instant a local calendar day starts: the first valid time of the day, the earlier one when it occurs twice.</summary>
    private static DateTime StartOfDay(TimeZoneInfo zone, DateOnly date)
    {
        DateTime local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30); // a daylight-saving jump over midnight: the day starts after the gap
        }

        TimeSpan offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    internal sealed class BucketRow
    {
        public int Bucket { get; set; }

        public int SignIns { get; set; }

        public int Failed { get; set; }
    }
}
