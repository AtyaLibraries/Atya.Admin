using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

public sealed class RolesTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Create_a_role_assign_it_and_see_the_effective_permissions()
    {
        await SignInAsync();
        string roleName = Unique("viewers-");

        // Create the role with one permission.
        await OpenFromNavigationAsync("Roles");
        await Page.GetByRole(AriaRole.Link, new() { Name = "New role" }).ClickAsync();
        await Expect(Heading("New role")).ToBeVisibleAsync();
        await Textbox("Name").FillAsync(roleName);
        await Textbox("Description").FillAsync("Created by the browser tests.");
        await Page.GetByRole(AriaRole.Checkbox, new() { Name = "View users", Exact = true }).CheckAsync();
        await Button("Create role").ClickAsync();
        await Expect(Page.GetByText("Role created.")).ToBeVisibleAsync();
        // The heading also holds an "Unused" badge, so match the name loosely.
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = roleName, Level = 1 })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Checkbox, new() { Name = "View users", Exact = true })).ToBeCheckedAsync();

        // The role is listed with one permission.
        await OpenFromNavigationAsync("Roles");
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = roleName })).ToHaveCountAsync(1);

        // Assign it to a new user.
        await CreateUserAsync("member");
        await Page.GetByRole(AriaRole.Checkbox, new() { Name = roleName, Exact = true }).CheckAsync();
        await Button("Save roles").ClickAsync();
        await Expect(Page.GetByText("Roles saved.")).ToBeVisibleAsync();

        // The effective permissions name the permission and the role that grants it.
        ILocator effective = Page.GetByRole(AriaRole.Region, new() { Name = "Effective permissions" });
        await Expect(effective.GetByText("View users", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(effective.GetByText("users.read", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(effective.GetByText(roleName, new() { Exact = true })).ToBeVisibleAsync();
    }
}
