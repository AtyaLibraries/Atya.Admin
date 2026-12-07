using System.Web;
using Atya.Admin.Email;

namespace Atya.Admin.Tests;

/// <summary>An email sender that keeps every email it is given, so tests can read the one-time links. Delivers nothing.</summary>
internal sealed class CapturingEmailSender : IAdminEmailSender
{
    private readonly List<AdminEmail> sent = [];

    public bool IsEnabled => true;

    public IReadOnlyList<AdminEmail> All
    {
        get
        {
            lock (sent)
            {
                return [.. sent];
            }
        }
    }

    public void Clear()
    {
        lock (sent)
        {
            sent.Clear();
        }
    }

    public ValueTask SendAsync(AdminEmail email, CancellationToken cancellationToken = default)
    {
        lock (sent)
        {
            sent.Add(email);
        }

        return ValueTask.CompletedTask;
    }

    public IReadOnlyList<AdminEmail> Of(string template) => [.. All.Where(e => e.Template == template)];

    public IReadOnlyList<AdminEmail> Of(string template, string to) =>
        [.. All.Where(e => e.Template == template && string.Equals(e.To, to, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The user id and token in the <c>link</c> value of <paramref name="email"/>.</summary>
    public static (string UserId, string Token) Link(AdminEmail email)
    {
        var uri = new Uri(email.Values["link"]);
        System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(uri.Query);
        return (query["user"]!, query["token"]!);
    }
}

/// <summary>A clock that starts at the real time and only moves when a test moves it.</summary>
internal sealed class MovableClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan by) => now += by;
}
