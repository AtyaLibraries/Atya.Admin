using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Atya.Admin.Tests;

/// <summary>
/// A real SMTP server for the Email module's tests: the Mailpit container (SMTP 1025, HTTP API 8025).
/// Messages are read back through Mailpit's HTTP API. When Docker is not available, <see cref="IsAvailable"/> is false and tests skip.
/// </summary>
public sealed class MailpitFixture : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IContainer? container;
    private HttpClient? api;

    public bool IsAvailable => container is not null;

    public string SmtpHost => container!.Hostname;

    public int SmtpPort => container!.GetMappedPublicPort(1025);

    public async ValueTask InitializeAsync()
    {
        try
        {
            container = new ContainerBuilder("axllent/mailpit:latest")
                .WithPortBinding(1025, true)
                .WithPortBinding(8025, true)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(8025).ForPath("/api/v1/info")))
                .Build();
            await container.StartAsync();
            api = new HttpClient { BaseAddress = new Uri($"http://{container.Hostname}:{container.GetMappedPublicPort(8025)}/") };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            container = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        api?.Dispose();
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    /// <summary>Gets the messages received for <paramref name="address"/> (every test uses its own unique address).</summary>
    public async Task<IReadOnlyList<MailpitMessage>> MessagesToAsync(string address, CancellationToken cancellationToken)
    {
        MailpitList list = (await api!.GetFromJsonAsync<MailpitList>("api/v1/messages?limit=1000", Json, cancellationToken))!;
        var found = new List<MailpitMessage>();
        foreach (MailpitSummary summary in list.Messages.Where(m => m.To.Any(t => string.Equals(t.Address, address, StringComparison.OrdinalIgnoreCase))))
        {
            found.Add((await api!.GetFromJsonAsync<MailpitMessage>($"api/v1/message/{summary.Id}", Json, cancellationToken))!);
        }

        return found;
    }

    /// <summary>Waits until at least <paramref name="count"/> messages arrived for <paramref name="address"/>.</summary>
    public async Task<IReadOnlyList<MailpitMessage>> WaitForMessagesAsync(string address, int count, CancellationToken cancellationToken)
    {
        IReadOnlyList<MailpitMessage> messages = [];
        for (int i = 0; i < 120; i++)
        {
            messages = await MessagesToAsync(address, cancellationToken);
            if (messages.Count >= count)
            {
                break;
            }

            await Task.Delay(250, cancellationToken);
        }

        return messages;
    }
}

public sealed record MailpitAddress(string Name, string Address);

public sealed record MailpitSummary(string Id, MailpitAddress From, List<MailpitAddress> To, string Subject);

public sealed record MailpitList(int Total, List<MailpitSummary> Messages);

public sealed record MailpitMessage(string Id, MailpitAddress From, List<MailpitAddress> To, string Subject, string Text, string Html);
