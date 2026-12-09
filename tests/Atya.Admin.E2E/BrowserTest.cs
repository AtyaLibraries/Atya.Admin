using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Atya.Admin.E2E;

/// <summary>
/// Base class for browser tests: a fresh browser context and page per test, signed-in helpers,
/// and a trace plus screenshot saved to <see cref="E2EFixture.ArtifactsDirectory"/> when the test fails.
/// </summary>
[Collection(E2EGroup.Name)]
public abstract class BrowserTest(E2EFixture fixture) : IAsyncLifetime
{
    /// <summary>A test that runs longer than this is hung: its browser context is closed so the pending call fails with a name.</summary>
    private static readonly TimeSpan HardLimit = TimeSpan.FromSeconds(120);

    private IBrowserContext? context;
    private readonly CancellationTokenSource watchdogStop = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> diagnostics = new();

    protected E2EFixture Fixture { get; } = fixture;

    protected IBrowserContext Context => context!;

    protected IPage Page { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        context = await Fixture.NewContextAsync();
        Page = await context.NewPageAsync();
        Page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                diagnostics.Enqueue($"console error: {message.Text} ({message.Location})");
            }
        };
        Page.PageError += (_, error) => diagnostics.Enqueue("page error: " + error);
        Page.RequestFailed += (_, request) => diagnostics.Enqueue($"request failed: {request.Method} {request.Url}: {request.Failure}");
        Page.Response += (_, response) =>
        {
            if (response.Status >= 400)
            {
                diagnostics.Enqueue($"response {response.Status}: {response.Request.Method} {response.Url}");
            }
        };
        IBrowserContext watched = context;
        _ = Task.Delay(HardLimit, watchdogStop.Token).ContinueWith(
            async _ =>
            {
                try
                {
                    await watched.CloseAsync();
                }
                catch (PlaywrightException)
                {
                }
            },
            watchdogStop.Token,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await watchdogStop.CancelAsync();
        watchdogStop.Dispose();
        if (context is null)
        {
            return;
        }

        bool failed = TestContext.Current.TestState?.Result == TestResult.Failed;
        if (failed)
        {
            await WriteDiagnosticsAsync();
            string name = Regex.Replace(TestContext.Current.Test?.TestDisplayName ?? "test", "[^A-Za-z0-9._-]+", "_");
            Directory.CreateDirectory(E2EFixture.ArtifactsDirectory);
            try
            {
                await Page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(E2EFixture.ArtifactsDirectory, name + ".png"), FullPage = true });
            }
            catch (PlaywrightException)
            {
                // The page may already be closed; the trace still has the screenshots.
            }

            await context.Tracing.StopAsync(new TracingStopOptions { Path = Path.Combine(E2EFixture.ArtifactsDirectory, name + ".zip") });
        }
        else
        {
            await context.Tracing.StopAsync();
        }

        await context.DisposeAsync();
    }

    /// <summary>Writes the browser's console errors, failed and 4xx/5xx requests, the URL and the visible text to the test output.</summary>
    private async Task WriteDiagnosticsAsync()
    {
        try
        {
            string text = await Page.InnerTextAsync("body", new PageInnerTextOptions { Timeout = 2000 });
            TestContext.Current.SendDiagnosticMessage($"[diagnostics] url: {Page.Url}{Environment.NewLine}[diagnostics] body text:{Environment.NewLine}{text}");
        }
        catch (PlaywrightException exception)
        {
            TestContext.Current.SendDiagnosticMessage("[diagnostics] could not read the page: " + exception.Message);
        }

        TestContext.Current.SendDiagnosticMessage("[diagnostics] browser events:" + Environment.NewLine + (diagnostics.IsEmpty ? "(none)" : string.Join(Environment.NewLine, diagnostics)));
    }

    protected static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];

    /// <summary>Opens the admin at <paramref name="path"/> (for example <c>/users</c>); the session cookie is kept.</summary>
    protected Task GoToAsync(string path) => Page.GotoAsync("/admin" + path);

    /// <summary>Signs in through the login page and waits for the home page.</summary>
    protected async Task SignInAsync(string email = E2EFixture.AdminEmail, string password = E2EFixture.AdminPassword)
    {
        await GoToAsync("/login");
        await Page.GetByLabel("Email").FillAsync(email);
        await Page.GetByLabel("Password").FillAsync(password);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Assertions.Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Home", Exact = true })).ToBeVisibleAsync();
    }

    /// <summary>Follows a sidebar link.</summary>
    protected Task OpenFromNavigationAsync(string name) =>
        Page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).ClickAsync();

    protected ILocator Heading(string name) => Page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true, Level = 1 });

    /// <summary>A text field by its visible label. Exact, because "Email" must not match "Email confirmed".</summary>
    protected ILocator Textbox(string label) => Page.GetByRole(AriaRole.Textbox, new() { Name = label, Exact = true });

    protected ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    protected ILocator Dialog => Page.GetByRole(AriaRole.Dialog);

    /// <summary>Creates a user through the UI and leaves the browser on its page.</summary>
    protected async Task<(string Email, string DisplayName, string Password)> CreateUserAsync(string prefix = "user")
    {
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string email = $"{prefix}-{suffix}@example.com";
        string displayName = $"{prefix} {suffix}";
        const string password = "Correct-horse-9battery";

        await OpenFromNavigationAsync("Users");
        await Page.GetByRole(AriaRole.Link, new() { Name = "New user" }).ClickAsync();
        await Textbox("Email").FillAsync(email);
        await Textbox("Display name").FillAsync(displayName);
        await Page.GetByLabel("Password").FillAsync(password);
        await Button("Create user").ClickAsync();
        await Assertions.Expect(Heading(displayName)).ToBeVisibleAsync();
        return (email, displayName, password);
    }
}
