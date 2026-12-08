using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

/// <summary>axe on every page: no serious or critical violations; lesser ones are written to the test output.</summary>
public sealed class AccessibilityTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Login_page() => await AuditAnonymousAsync("/login", Heading("Sign in"));

    [Fact]
    public async Task Home_page() => await AuditAsync("/", Heading("Home"));

    [Fact]
    public async Task System_page() => await AuditAsync("/system", Heading("System"));

    [Fact]
    public async Task Users_list() => await AuditAsync("/users", Heading("Users"), Page.GetByRole(AriaRole.Table, new() { Name = "Users" }));

    [Fact]
    public async Task User_page()
    {
        await SignInAsync();
        await OpenFromNavigationAsync("Users");
        await Page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Link, new() { Name = E2EFixture.AdminEmail }).First.ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Effective permissions" })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Account internals" }).GetByLabel("Failed sign-in attempts")).ToBeVisibleAsync();
        await RunAxeAsync();
    }

    [Fact]
    public async Task Roles_list() => await AuditAsync("/roles", Heading("Roles"), Page.GetByRole(AriaRole.Table, new() { Name = "Roles" }));

    [Fact]
    public async Task Role_page()
    {
        await SignInAsync();
        await OpenFromNavigationAsync("Roles");
        await Page.GetByRole(AriaRole.Link, new() { Name = "super-admin" }).First.ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Members" })).ToBeVisibleAsync();
        await RunAxeAsync();
    }

    [Fact]
    public async Task New_role_page() => await AuditAsync("/roles/new", Heading("New role"), Page.GetByRole(AriaRole.Checkbox, new() { Name = "View users", Exact = true }));

    [Fact]
    public async Task Settings_page() => await AuditAsync("/settings", Heading("Settings"), Page.GetByRole(AriaRole.Spinbutton, new() { Name = "Default page size" }));

    [Fact]
    public async Task Audit_log() => await AuditAsync("/audit", Heading("Audit log"), Page.GetByRole(AriaRole.Table, new() { Name = "Audit log" }));

    [Fact]
    public async Task Email_page() => await AuditAsync("/email", Heading("Email"), Page.GetByRole(AriaRole.Region, new() { Name = "Templates" }));

    [Fact]
    public async Task Template_editor()
    {
        // Opened from the list: a template key contains a dot, which the server's SPA fallback treats as a file extension on a direct visit.
        await SignInAsync();
        await GoToAsync("/email");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Edit Invitation", Exact = true }).ClickAsync();
        await Expect(Heading("Invitation")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Textbox, new() { Name = "HTML body" })).ToBeVisibleAsync();
        await RunAxeAsync(excludePreviewFrame: true);
    }

    [Fact]
    public async Task Forgot_password_page() => await AuditAnonymousAsync("/forgot-password", Heading("Forgot password"));

    [Fact]
    public async Task My_account() => await AuditAsync("/account", Heading("My account"), Page.GetByRole(AriaRole.Region, new() { Name = "Sessions" }));

    private async Task AuditAnonymousAsync(string path, ILocator ready)
    {
        await GoToAsync(path);
        await Expect(ready).ToBeVisibleAsync();
        await RunAxeAsync();
    }

    private async Task AuditAsync(string path, ILocator heading, ILocator? ready = null)
    {
        await SignInAsync();
        await GoToAsync(path);
        await Expect(heading).ToBeVisibleAsync();
        if (ready is not null)
        {
            await Expect(ready).ToBeVisibleAsync();
        }

        await RunAxeAsync();
    }

    private async Task RunAxeAsync(bool excludePreviewFrame = false)
    {
        await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        // The email preview is a sandboxed frame without scripts: axe cannot run inside it and would wait for it.
        AxeResult result = excludePreviewFrame
            ? await Page.RunAxe(new AxeRunContext { Exclude = [new AxeSelector("iframe[title='Email preview']")] })
            : await Page.RunAxe();

        var blocking = result.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        foreach (AxeResultItem violation in result.Violations.Where(v => v.Impact is not ("serious" or "critical")))
        {
            TestContext.Current.SendDiagnosticMessage($"[{Page.Url}] {violation.Impact}: {violation.Id}: {violation.Help} ({violation.Nodes.Length} node(s))");
        }

        string report = string.Join(
            Environment.NewLine,
            blocking.Select(v => $"{v.Impact}: {v.Id}: {v.Help}{Environment.NewLine}" +
                string.Join(Environment.NewLine, v.Nodes.Select(n => "    " + string.Join(" ", n.Target) + Environment.NewLine + "      " + n.Html))));
        blocking.Should().BeEmpty("axe found serious or critical violations on {0}:{1}{2}", Page.Url, Environment.NewLine, report);
    }
}
