using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

public sealed class UsersTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Create_search_edit_disable_and_enable_a_user()
    {
        await SignInAsync();
        (string email, string displayName, _) = await CreateUserAsync();
        await Expect(Page.GetByText("User created.")).ToBeVisibleAsync();

        // Search finds exactly this user; others do not match.
        await OpenFromNavigationAsync("Users");
        await Page.GetByLabel("Search users").FillAsync(email);
        ILocator row = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = email });
        await Expect(row).ToHaveCountAsync(1);
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = E2EFixture.AdminEmail })).ToHaveCountAsync(0);

        await Page.GetByLabel("Search users").FillAsync("no-such-user-" + Guid.NewGuid().ToString("N"));
        await Expect(Page.GetByText("No users match your filters")).ToBeVisibleAsync();
        await Button("Clear filters").ClickAsync();
        await Expect(Page.GetByLabel("Search users")).ToHaveValueAsync(string.Empty);

        // Edit.
        await Page.GetByLabel("Search users").FillAsync(email);
        await row.GetByRole(AriaRole.Link, new() { Name = displayName }).ClickAsync();
        await Expect(Heading(displayName)).ToBeVisibleAsync();
        string renamed = displayName + " renamed";
        await Textbox("Display name").FillAsync(renamed);
        await Button("Save changes").First.ClickAsync();
        await Expect(Page.GetByText("Changes saved.")).ToBeVisibleAsync();
        await Expect(Heading(renamed)).ToBeVisibleAsync();

        // Disable asks for confirmation, enable does not.
        await Button("Disable user").ClickAsync();
        await Expect(Dialog).ToBeVisibleAsync();
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Disable user", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("User disabled.")).ToBeVisibleAsync();
        await Expect(Button("Enable user")).ToBeVisibleAsync();

        await Button("Enable user").ClickAsync();
        await Expect(Page.GetByText("User enabled.")).ToBeVisibleAsync();
        await Expect(Button("Disable user")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Disabled_user_cannot_sign_in()
    {
        await SignInAsync();
        (string email, _, string password) = await CreateUserAsync("blocked");
        await Button("Disable user").ClickAsync();
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Disable user", Exact = true }).ClickAsync();
        await Expect(Button("Enable user")).ToBeVisibleAsync();

        await Button("Sign out").ClickAsync();
        await Expect(Heading("Sign in")).ToBeVisibleAsync();
        await Page.GetByLabel("Email").FillAsync(email);
        await Page.GetByLabel("Password").FillAsync(password);
        await Button("Sign in").ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
        await Expect(Heading("Sign in")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Creating_a_user_with_a_short_password_shows_the_field_error()
    {
        await SignInAsync();
        await OpenFromNavigationAsync("Users");
        await Page.GetByRole(AriaRole.Link, new() { Name = "New user" }).ClickAsync();
        await Textbox("Email").FillAsync($"short-{Guid.NewGuid():N}@example.com");
        await Textbox("Display name").FillAsync("Short Password");
        await Page.GetByLabel("Password").FillAsync("short");
        await Button("Create user").ClickAsync();

        await Expect(Heading("New user")).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Password")).ToHaveAttributeAsync("aria-invalid", "true");
    }
}
