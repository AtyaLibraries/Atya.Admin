using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

/// <summary>Custom profile fields declared by the demo module: <c>demo.department</c> (admin) and <c>demo.time-zone</c> (admin and user).</summary>
public sealed class ProfileFieldsTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Admin_sets_a_department_and_filters_the_users_list_by_it()
    {
        await SignInAsync();
        (string email, string displayName, _) = await CreateUserAsync("dept");

        ILocator profile = Page.GetByRole(AriaRole.Region, new() { Name = "Profile", Exact = true });
        await Expect(profile).ToBeVisibleAsync();
        await profile.GetByLabel("Department").SelectOptionAsync("Engineering");
        await profile.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(profile.GetByText("Profile saved.")).ToBeVisibleAsync();

        // The value survives a reload.
        await Page.ReloadAsync();
        await Expect(Heading(displayName)).ToBeVisibleAsync();
        await Expect(profile.GetByLabel("Department")).ToHaveValueAsync("Engineering");

        // The list has a Department column and a filter on it.
        await OpenFromNavigationAsync("Users");
        await Expect(Page.GetByRole(AriaRole.Columnheader, new() { Name = "Department" })).ToBeVisibleAsync();
        await Page.GetByLabel("Filter by field").SelectOptionAsync(new SelectOptionValue { Label = "Department" });
        await Page.GetByLabel("Filter Department value").SelectOptionAsync("Engineering");
        ILocator row = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = email });
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row).ToContainTextAsync("Engineering");
        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"field=demo.department&fieldValue=Engineering"));

        // Another department does not list the user.
        await Page.GetByLabel("Filter Department value").SelectOptionAsync("Sales");
        await Expect(row).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task User_sets_their_time_zone_on_my_account()
    {
        await SignInAsync();
        (string email, _, string password) = await CreateUserAsync("tz");

        // A user without a role cannot open the admin: give this one a role first.
        await Page.GetByRole(AriaRole.Checkbox, new() { Name = "super-admin", Exact = true }).CheckAsync();
        await Button("Save roles").ClickAsync();
        await Expect(Page.GetByText("Roles saved.")).ToBeVisibleAsync();

        await Button("Sign out").ClickAsync();
        await Expect(Heading("Sign in")).ToBeVisibleAsync();
        await SignInAsync(email, password);

        await GoToAsync("/account");
        await Expect(Heading("My account")).ToBeVisibleAsync();
        ILocator details = Page.GetByRole(AriaRole.Region, new() { Name = "Profile details", Exact = true });
        await Expect(details).ToBeVisibleAsync();

        // Only the fields a user may edit are shown.
        await Expect(details.GetByLabel("Department")).ToHaveCountAsync(0);
        await details.GetByLabel("Time zone").FillAsync("Europe/Berlin");
        await details.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(details.GetByText("Profile saved.")).ToBeVisibleAsync();

        await Page.ReloadAsync();
        await Expect(details.GetByLabel("Time zone")).ToHaveValueAsync("Europe/Berlin");
    }
}
