using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

public sealed class SignInTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Anonymous_visitor_is_sent_to_the_login_page()
    {
        await GoToAsync("/users");

        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/admin/login$"));
        await Expect(Heading("Sign in")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Wrong_password_shows_an_error_and_stays_on_the_login_page()
    {
        await GoToAsync("/login");
        await Page.GetByLabel("Email").FillAsync(E2EFixture.AdminEmail);
        await Page.GetByLabel("Password").FillAsync("not-the-password-1234");
        await Button("Sign in").ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
        await Expect(Heading("Sign in")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Sign_in_and_sign_out()
    {
        await SignInAsync();

        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "My account" })).ToContainTextAsync(E2EFixture.AdminEmail);
        await Expect(Page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).GetByRole(AriaRole.Link, new() { Name = "Users", Exact = true })).ToBeVisibleAsync();

        await Button("Sign out").ClickAsync();

        await Expect(Heading("Sign in")).ToBeVisibleAsync();
        await GoToAsync("/users");
        await Expect(Heading("Sign in")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Ended_session_returns_to_the_login_page_with_a_message()
    {
        await SignInAsync();
        await OpenFromNavigationAsync("Users");
        await Expect(Heading("Users")).ToBeVisibleAsync();

        // The server no longer knows this browser: the next API call is a 401.
        await Context.ClearCookiesAsync();
        await OpenFromNavigationAsync("Roles");

        await Expect(Heading("Sign in")).ToBeVisibleAsync();
        await Expect(Page.GetByText("Your session has ended. Sign in again.")).ToBeVisibleAsync();


        // Signing in again returns to the page that was open.
        await Page.GetByLabel("Email").FillAsync(E2EFixture.AdminEmail);
        await Page.GetByLabel("Password").FillAsync(E2EFixture.AdminPassword);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Expect(Heading("Roles")).ToBeVisibleAsync();
    }
}
