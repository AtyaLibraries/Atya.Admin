using Atya.Admin.Email;

namespace Atya.Admin.E2E;

/// <summary>
/// Replaces the Email module's sender in the browser-test host, so a test can read the one-time link of an email
/// (forgot password, invitation) without an SMTP server. Nothing is delivered.
/// </summary>
public sealed class CapturingEmailSender : IAdminEmailSender
{
    private readonly List<AdminEmail> sent = [];

    public bool IsEnabled => true;

    public ValueTask SendAsync(AdminEmail email, CancellationToken cancellationToken = default)
    {
        lock (sent)
        {
            sent.Add(email);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Waits for an email of <paramref name="template"/> to <paramref name="to"/> and returns its <c>link</c> value.</summary>
    public async Task<string> WaitForLinkAsync(string template, string to)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            lock (sent)
            {
                AdminEmail? mail = sent.LastOrDefault(e => e.Template == template && string.Equals(e.To, to, StringComparison.OrdinalIgnoreCase));
                if (mail is not null)
                {
                    return mail.Values["link"];
                }
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"No '{template}' email to {to} was sent.");
    }
}
