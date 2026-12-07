using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

public sealed class AuditTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Earlier_actions_appear_in_the_audit_log()
    {
        await SignInAsync();
        (string email, _, _) = await CreateUserAsync("audited");
        await Button("Disable user").ClickAsync();
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Disable user", Exact = true }).ClickAsync();
        await Expect(Button("Enable user")).ToBeVisibleAsync();

        await OpenFromNavigationAsync("Audit log");
        await Expect(Heading("Audit log")).ToBeVisibleAsync();
        await Page.GetByLabel("Search audit log").FillAsync(email);

        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "users.create" })).ToHaveCountAsync(1);
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "users.disable" })).ToHaveCountAsync(1);
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "users.create" }).GetByText(E2EFixture.AdminEmail)).ToBeVisibleAsync();

        // The sign-in of this test is in the log as well.
        await Page.GetByLabel("Search audit log").FillAsync("auth.login");
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "auth.login" }).First).ToBeVisibleAsync();
    }
}
