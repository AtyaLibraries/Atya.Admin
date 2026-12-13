using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

/// <summary>The System page. The demo host of these tests still has its bootstrap password configured, which is warning ADMW003.</summary>
public sealed class SystemPageTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Configuration_warnings_are_listed_with_what_to_do()
    {
        await SignInAsync();
        await OpenFromNavigationAsync("System");

        ILocator panel = Page.GetByRole(AriaRole.Region, new() { Name = "Configuration warnings" });
        ILocator warning = panel.GetByRole(AriaRole.Status).Filter(new() { HasText = "ADMW003" });

        await Expect(warning).ToContainTextAsync("The bootstrap password is still in the configuration");
        await Expect(warning).ToContainTextAsync("Remove 'Admin:Bootstrap:Password'");
    }
}
