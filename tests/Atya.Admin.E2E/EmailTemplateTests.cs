using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

public sealed class EmailTemplateTests(E2EFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task Change_the_subject_preview_it_save_and_reset()
    {
        var cspViolations = new List<string>();
        Page.Console += (_, message) =>
        {
            if (message.Text.Contains("Content Security Policy", StringComparison.OrdinalIgnoreCase) || message.Text.Contains("Content-Security-Policy", StringComparison.OrdinalIgnoreCase))
            {
                cspViolations.Add(message.Text);
            }
        };

        await SignInAsync();
        await GoToAsync("/email");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Edit Invitation", Exact = true }).ClickAsync();
        await Expect(Heading("Invitation")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Textbox, new() { Name = "HTML body" })).ToBeVisibleAsync();
        await Expect(Page.Locator("iframe[title='Email preview']")).ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex("/api/admin/email/templates/preview/"));

        string subject = Unique("E2E subject ");
        await Textbox("Subject").FillAsync(subject);
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Preview" }).GetByText(subject, new() { Exact = true })).ToBeVisibleAsync();

        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Template saved.")).ToBeVisibleAsync();
        await Expect(Page.GetByText("Customised", new() { Exact = true }).First).ToBeVisibleAsync();

        await Button("Reset to default").ClickAsync();
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Reset to default", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("Template reset to the default.")).ToBeVisibleAsync();
        await Expect(Textbox("Subject")).Not.ToHaveValueAsync(subject);

        cspViolations.Should().BeEmpty("the code editor must work under the strict Content-Security-Policy");
    }

    [Fact]
    public async Task Template_editor_survives_a_reload_and_a_direct_visit()
    {
        await SignInAsync();
        await GoToAsync("/email/templates/admin.invitation");
        await Expect(Heading("Invitation")).ToBeVisibleAsync();

        await Page.ReloadAsync();
        await Expect(Heading("Invitation")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Textbox, new() { Name = "HTML body" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Forgot_password_sends_a_link_that_sets_a_new_password()
    {
        await SignInAsync();
        (string email, _, string oldPassword) = await CreateUserAsync("forgot");
        await Button("Sign out").ClickAsync();
        await Expect(Heading("Sign in")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Link, new() { Name = "Forgot password?" }).ClickAsync();
        await Expect(Heading("Forgot password")).ToBeVisibleAsync();
        await Textbox("Email").FillAsync(email);
        await Button("Send reset link").ClickAsync();
        await Expect(Page.GetByText("If an account exists for that email, we sent a link to reset the password.")).ToBeVisibleAsync();

        string link = await Fixture.Emails.WaitForLinkAsync("admin.password-reset", email);
        await Page.GotoAsync(link);
        await Expect(Heading("Reset password")).ToBeVisibleAsync();

        const string newPassword = "Fresh-orchid-77-plateau";
        await Textbox("New password").FillAsync(newPassword);
        await Textbox("Confirm new password").FillAsync(newPassword);
        await Button("Change password").ClickAsync();
        await Expect(Page.GetByText("Your password was changed. Sign in with the new password.")).ToBeVisibleAsync();

        // The link works once.
        await Page.GotoAsync(link);
        await Textbox("New password").FillAsync(newPassword);
        await Textbox("Confirm new password").FillAsync(newPassword);
        await Button("Change password").ClickAsync();
        await Expect(Page.GetByText("This link is invalid or has expired.")).ToBeVisibleAsync();

        // The new password signs in. The new user holds no role, so the admin says there is no access.
        await GoToAsync("/login");
        await Page.GetByLabel("Email").FillAsync(email);
        await Page.GetByLabel("Password").FillAsync(newPassword);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("You don't have access to the admin")).ToBeVisibleAsync();

        // The old password no longer works.
        await Context.ClearCookiesAsync();
        await GoToAsync("/login");
        await Page.GetByLabel("Email").FillAsync(email);
        await Page.GetByLabel("Password").FillAsync(oldPassword);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
    }
}
