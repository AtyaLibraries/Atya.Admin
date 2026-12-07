using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

public sealed class SettingsTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Change_a_setting_then_reset_it_and_read_the_history()
    {
        await SignInAsync();
        await OpenFromNavigationAsync("Settings");
        await Expect(Heading("Settings")).ToBeVisibleAsync();

        ILocator setting = Page.GetByRole(AriaRole.Group, new() { Name = "Default page size", Exact = true });
        ILocator input = setting.GetByRole(AriaRole.Spinbutton, new() { Name = "Default page size", Exact = true });
        await Expect(input).ToHaveValueAsync("20");

        await input.FillAsync("25");
        await setting.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(setting.GetByText("Saved.")).ToBeVisibleAsync();
        await Expect(setting.GetByText("Changed by")).ToBeVisibleAsync();

        // The change survives a reload.
        await Page.ReloadAsync();
        await Expect(input).ToHaveValueAsync("25");

        await setting.GetByRole(AriaRole.Button, new() { Name = "Reset to default" }).ClickAsync();
        await Expect(setting.GetByText("Reset to default.")).ToBeVisibleAsync();
        await Expect(input).ToHaveValueAsync("20");
        await Expect(setting.GetByText("Default", new() { Exact = true })).ToBeVisibleAsync();

        // History lists the change and the reset.
        await setting.GetByRole(AriaRole.Button, new() { Name = "History" }).ClickAsync();
        await Expect(Dialog).ToBeVisibleAsync();
        await Expect(Dialog.GetByRole(AriaRole.Heading, new() { Name = "History: Default page size" })).ToBeVisibleAsync();
        await Expect(Dialog.GetByRole(AriaRole.Row)).ToHaveCountAsync(3); // header + change + reset
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Expect(Dialog).ToHaveCountAsync(0);
    }
}
