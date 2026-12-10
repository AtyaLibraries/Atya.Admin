using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

/// <summary>
/// Home dashboard and Security report. Other tests sign in too, so numbers are asserted as "at least".
/// The failed sign-in uses an address that does not exist, so the shared admin account is never locked out.
/// </summary>
public sealed class DashboardTests(E2EFixture fixture) : BrowserTest(fixture)
{
    private async Task FailedSignInAsync()
    {
        await GoToAsync("/login");
        await Page.GetByLabel("Email").FillAsync($"nobody-{Guid.NewGuid():N}@example.com");
        await Page.GetByLabel("Password").FillAsync("wrong-password-123");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Home_shows_cards_and_chart_after_a_failed_and_a_successful_sign_in()
    {
        await FailedSignInAsync();
        await SignInAsync();

        // Link names are "<label> <value> <hint>": the value must be 1 or more.
        await Expect(Page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Sign-ins today [1-9]\d*") })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Failed sign-ins today [1-9]\d*") })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Users [1-9]\d*") })).ToBeVisibleAsync();

        // The cards filter the audit log by the sign-in actions (search matches the action name), so two-factor and passkey sign-ins are included.
        await Expect(Page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Sign-ins today") })).ToHaveAttributeAsync("href", new Regex(@"/audit\?search=auth\.login&outcome=succeeded&from=\d{4}-\d{2}-\d{2}$"));
        await Expect(Page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Failed sign-ins today") })).ToHaveAttributeAsync("href", new Regex(@"/audit\?search=auth\.login&outcome=failed&from=\d{4}-\d{2}-\d{2}$"));

        // The chart: one focusable day per entry, today last, with the same numbers.
        ILocator days = Page.GetByRole(AriaRole.Img, new() { NameRegex = new Regex(@": \d+ sign-ins, \d+ failed$") });
        await Expect(days).ToHaveCountAsync(14);
        await Expect(days.Last).ToHaveAttributeAsync("aria-label", new Regex(@": [1-9]\d* sign-ins, [1-9]\d* failed$"));

        await Page.GetByRole(AriaRole.Button, new() { Name = "Show data table" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Table).Filter(new() { HasText = "Failed sign-ins" }).GetByRole(AriaRole.Row)).ToHaveCountAsync(15);

        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Most failed sign-ins" }).GetByRole(AriaRole.Listitem)).Not.ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Recent activity" }).GetByRole(AriaRole.Listitem)).Not.ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Region, new() { NameRegex = new Regex("^Installed modules") })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_card_opens_its_security_report_section_with_the_admin_listed()
    {
        await SignInAsync();

        await Page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Admins without two-factor \d+") }).ClickAsync();
        await Expect(Heading("Security report")).ToBeVisibleAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("#admins-without-two-factor$"));

        ILocator section = Page.GetByRole(AriaRole.Region, new() { NameRegex = new Regex("^Admins without two-factor") });
        await Expect(section.GetByRole(AriaRole.Link, new() { Name = E2EFixture.AdminEmail })).ToBeVisibleAsync();

        // The section is scrolled into view, also after the data arrived.
        await Expect(section).ToBeInViewportAsync();

        foreach (string title in new[] { "Unused accounts", "Locked accounts", "Unused roles" })
        {
            await Expect(Page.GetByRole(AriaRole.Region, new() { NameRegex = new Regex("^" + title) })).ToBeVisibleAsync();
        }
    }
}
