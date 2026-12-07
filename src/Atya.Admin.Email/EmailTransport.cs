using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Atya.Admin.Email;

/// <summary>Delivers one message over SMTP. Replaceable so a host can use another transport.</summary>
internal interface IEmailTransport
{
    Task SendAsync(MimeMessage message, SmtpOptions options, CancellationToken cancellationToken);
}

/// <summary>The MailKit SMTP transport: one short connection per message.</summary>
internal sealed class MailKitEmailTransport : IEmailTransport
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task SendAsync(MimeMessage message, SmtpOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);

        using var client = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
        SecureSocketOptions secure = options.Security switch
        {
            EmailSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
            EmailSecurity.None => SecureSocketOptions.None,
            _ => SecureSocketOptions.StartTls,
        };

        await client.ConnectAsync(options.Host!, options.Port, secure, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(options.UserName))
        {
            await client.AuthenticateAsync(options.UserName, options.Password ?? string.Empty, cancellationToken).ConfigureAwait(false);
        }

        await client.SendAsync(new SmtpSendRequest(message), cancellationToken).ConfigureAwait(false);
        await client.DisconnectAsync(true, cancellationToken).ConfigureAwait(false);
    }
}
