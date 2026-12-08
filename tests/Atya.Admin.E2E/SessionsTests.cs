using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

/// <summary>Step 9: active sessions. Two browsers signed in as the same user; one ends the other.</summary>
public sealed class SessionsTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Another_device_can_be_signed_out_from_my_account()
    {
        // Browser A is the test's own page. Browser B is a second, isolated context.
        await SignInAsync();
        IBrowserContext contextB = await Fixture.NewContextAsync();
        try
        {
            IPage pageB = await contextB.NewPageAsync();
            await pageB.GotoAsync("/admin/login");
            await pageB.GetByLabel("Email").FillAsync(E2EFixture.AdminEmail);
            await pageB.GetByLabel("Password").FillAsync(E2EFixture.AdminPassword);
            await pageB.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
            await Expect(pageB.GetByRole(AriaRole.Heading, new() { Name = "Home", Exact = true })).ToBeVisibleAsync();

            await pageB.GotoAsync("/admin/account");
            ILocator section = pageB.GetByRole(AriaRole.Region, new() { Name = "Where you're signed in" });
            ILocator rows = section.GetByRole(AriaRole.Row);
            await Expect(section.GetByText("This device")).ToHaveCountAsync(1);
            Assert.True(await rows.CountAsync() >= 3, "B should list its own session and A's (plus a header row).");

            // The most recently active other session is A's.
            await section.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Sign out (?!all)") }).First.ClickAsync();
            ILocator dialog = pageB.GetByRole(AriaRole.Dialog);
            await Expect(dialog).ToBeVisibleAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Sign out", Exact = true }).ClickAsync();
            await Expect(section.GetByRole(AriaRole.Alert).Or(section.GetByText("Signed out "))).ToBeVisibleAsync();

            // A's next navigation lands on the sign-in page.
            await GoToAsync("/account");
            await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Sign in", Exact = true })).ToBeVisibleAsync();
            Assert.Contains("/login", Page.Url);

            // B is still signed in.
            await pageB.ReloadAsync();
            await Expect(pageB.GetByRole(AriaRole.Heading, new() { Name = "My account", Exact = true })).ToBeVisibleAsync();
        }
        finally
        {
            await contextB.CloseAsync();
        }
    }
}
