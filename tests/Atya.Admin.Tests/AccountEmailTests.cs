using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atya.Admin.Access;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Settings;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atya.Admin.Tests;

/// <summary>Platform email templates: no database needed.</summary>
public sealed partial class PlatformEmailTemplateTests
{
    private static readonly string[] Automatic = ["productName", "recipientName"];

    [Fact]
    public void The_platform_declares_every_account_email_with_exactly_the_placeholders_it_uses()
    {
        IReadOnlyList<EmailTemplateDefinition> templates = AdminEmailTemplates.Platform;

        templates.Select(t => t.Key).Should().BeEquivalentTo(
        [
            "admin.invitation", "admin.password-reset", "admin.email-verification",
            "admin.alert.new-sign-in", "admin.alert.password-changed", "admin.alert.two-factor-changed",
            "admin.alert.passkey-changed", "admin.alert.account-disabled", "admin.alert.recovery-codes",
        ]);
        foreach (EmailTemplateDefinition template in templates)
        {
            string[] used = new[] { template.Subject, template.Html, template.Text }
                .SelectMany(text => Placeholder().Matches(text).Select(m => m.Groups[1].Value))
                .Except(Automatic)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();

            template.Placeholders.Order(StringComparer.Ordinal).Should().Equal(used, template.Key + " declares exactly what it uses");
            template.Placeholders.Should().OnlyHaveUniqueItems();
            template.Placeholders.Should().NotContain(Automatic);
            template.Key.Should().StartWith("admin.");
            template.DisplayName.Should().NotBeNullOrWhiteSpace();
        }

        templates.Select(t => t.Key).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36", "Chrome on Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 Edg/120.0.0.0", "Edge on Windows")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Safari/605.1.15", "Safari on macOS")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:121.0) Gecko/20100101 Firefox/121.0", "Firefox on Linux")]
    [InlineData("curl/8.0", "an unknown browser")]
    [InlineData("", "an unknown browser")]
    public void The_browser_is_described_in_a_few_words(string userAgent, string expected) =>
        AdminAccountEmails.DescribeBrowser(userAgent).Should().Be(expected);

    [GeneratedRegex(@"\{\{(\w+)\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Placeholder();
}

[Collection(PostgresGroup.Name)]
public sealed class AccountEmailTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string NewPassword = "brand-new-passphrase-77";
    private const string BaseUrl = "https://admin.example.test";
    private const string InvalidLink = "This link is invalid or has expired.";
    private const string InvalidInvitation = "This invitation link is invalid or has expired.";

    private readonly CapturingEmailSender sender = new();
    private readonly MovableClock clock = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Api(string path) => new("/api/admin" + path, UriKind.Relative);

    // ---- invitations (#59) ----------------------------------------------------------------------------------------

    [Fact]
    public async Task An_invitation_is_emailed_and_accepting_it_sets_the_password_signs_in_and_works_once()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage invite = await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("newbie@example.test", "Newbie Person", null), Ct);

        invite.StatusCode.Should().Be(HttpStatusCode.Created);
        UserResponse invited = (await invite.Content.ReadFromJsonAsync<UserResponse>(Ct))!;
        invited.IsInvited.Should().BeTrue();
        invited.InvitedAt.Should().NotBeNull();
        invited.EmailConfirmed.Should().BeFalse();
        AdminEmail mail = sender.Of("admin.invitation").Should().ContainSingle().Subject;
        mail.To.Should().Be("newbie@example.test");
        mail.ToName.Should().Be("Newbie Person");
        mail.Values.Keys.Should().BeEquivalentTo("link", "inviterName", "expiresAt");
        mail.Values["inviterName"].Should().Be("Test Admin");
        mail.Values["link"].Should().StartWith($"{BaseUrl}/admin/accept-invite?user={invited.Id}&token=");
        (string userId, string token) = CapturingEmailSender.Link(mail);
        invite.Content.Headers.ContentLength.Should().BeGreaterThan(0);
        (await invite.Content.ReadAsStringAsync(Ct)).Should().NotContain(token, "the token only goes to the invitee");

        using HttpClient anonymous = NewClient(factory);
        HttpResponseMessage check = await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(userId, token), Ct);
        check.StatusCode.Should().Be(HttpStatusCode.OK);
        InvitationInfoResponse info = (await check.Content.ReadFromJsonAsync<InvitationInfoResponse>(Ct))!;
        info.Email.Should().Be("newbie@example.test");
        info.DisplayName.Should().Be("Newbie Person");

        // Password rules apply, and a refused password does not use the link up.
        HttpResponseMessage weak = await anonymous.PostAsJsonAsync(Api("/auth/invitation/accept"), new AcceptInvitationRequest(userId, token, "short"), Ct);
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(weak)).Should().ContainKey("password");
        HttpResponseMessage empty = await anonymous.PostAsJsonAsync(Api("/auth/invitation/accept"), new AcceptInvitationRequest(userId, token, ""), Ct);
        (await ErrorsAsync(empty)).Should().ContainKey("password");

        HttpResponseMessage accepted = await anonymous.PostAsJsonAsync(Api("/auth/invitation/accept"), new AcceptInvitationRequest(userId, token, "sunrise-over-the-hills-42"), Ct);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);
        CurrentUserResponse me = (await accepted.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct))!;
        me.Email.Should().Be("newbie@example.test");
        me.EmailConfirmed.Should().BeTrue();
        (await anonymous.GetFromJsonAsync<CurrentUserResponse>(Api("/auth/me"), Ct))!.Email.Should().Be("newbie@example.test"); // signed in

        UserResponse after = (await admin.GetFromJsonAsync<UserResponse>(Api("/users/" + invited.Id), Ct))!;
        after.IsInvited.Should().BeFalse();
        after.InvitedAt.Should().BeNull();
        after.EmailConfirmed.Should().BeTrue();

        // Single use.
        HttpResponseMessage again = await anonymous.PostAsJsonAsync(Api("/auth/invitation/accept"), new AcceptInvitationRequest(userId, token, "another-long-passphrase-9"), Ct);
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(again)).Should().Be(InvalidInvitation);
        HttpResponseMessage checkAgain = await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(userId, token), Ct);
        (await DetailAsync(checkAgain)).Should().Be(InvalidInvitation);

        using HttpClient later = await SignInAsync(factory, "newbie@example.test", "sunrise-over-the-hills-42");
        (await later.GetAsync(Api("/auth/me"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_invited_user_cannot_sign_in_with_a_password_and_bad_links_are_refused()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("newbie@example.test", "Newbie Person", null), Ct);
        (string userId, string token) = CapturingEmailSender.Link(sender.Of("admin.invitation").Single());
        using HttpClient anonymous = NewClient(factory);

        HttpResponseMessage login = await anonymous.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("newbie@example.test", "sunrise-over-the-hills-42"), Ct);
        login.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await DetailAsync(login)).Should().Be("Invalid email or password.");

        foreach ((string? id, string? tk) in new (string?, string?)[] { (userId, "garbage"), (userId, null), (userId, ""), (Guid.NewGuid().ToString(), token), ("not-a-guid", token), (null, token) })
        {
            HttpResponseMessage check = await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(id, tk), Ct);
            check.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(check)).Should().Be(InvalidInvitation);
            HttpResponseMessage accept = await anonymous.PostAsJsonAsync(Api("/auth/invitation/accept"), new AcceptInvitationRequest(id, tk, "sunrise-over-the-hills-42"), Ct);
            accept.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(accept)).Should().Be(InvalidInvitation);
        }

        // A token made for another purpose is no invitation.
        string otherUser = Guid.NewGuid().ToString();
        await CreateUserAsync(factory, "plain@example.test", "Plain User", emailConfirmed: false);
        await admin.PostAsync(Api($"/users/{await IdOfAsync(factory, "plain@example.test")}/email/send-verification"), content: null, Ct);
        (string plainId, string verifyToken) = CapturingEmailSender.Link(sender.Of("admin.email-verification").Single());
        otherUser.Should().NotBe(plainId);
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(userId, verifyToken), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Disabled in the meantime: the link stops working.
        await SetLockoutEndAsync(factory, userId, DateTimeOffset.MaxValue);
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(userId, token), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Invite_validates_like_create_and_needs_users_write()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "taken@example.test", "Taken");
        await CreateUserAsync(factory, "reader@example.test", "Reader", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");

        HttpResponseMessage invalid = await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("not-an-email", " ", null), Ct);
        HttpResponseMessage duplicate = await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("TAKEN@example.test", "Someone", null), Ct);
        HttpResponseMessage unknownRole = await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("new@example.test", "New", [Guid.NewGuid()]), Ct);
        HttpResponseMessage forbidden = await reader.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("new@example.test", "New", null), Ct);

        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(invalid)).Keys.Should().BeEquivalentTo("email", "displayName");
        (await ErrorsAsync(duplicate)).Should().ContainKey("email");
        (await ErrorsAsync(unknownRole)).Should().ContainKey("roleIds");
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        sender.All.Should().BeEmpty("nothing was sent for a refused invitation");
    }

    [Fact]
    public async Task Inviting_with_roles_needs_the_assign_permission_and_only_roles_the_caller_holds()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        AdminRole small = await CreateRoleAsync(factory, UsersModule.ReadPermission);
        AdminRole big = await CreateRoleAsync(factory, UsersModule.ReadPermission, UsersModule.DeletePermission);
        AdminRole superAdmin = await FindRoleAsync(factory, AdminPermissions.SuperAdminRole);
        await CreateUserAsync(factory, "assigner@example.test", "Assigner", permissions: [AdminPermissions.AdminAccess, UsersModule.WritePermission, UsersModule.ReadPermission, AccessModule.RolesAssignPermission]);
        await CreateUserAsync(factory, "writer@example.test", "Writer", permissions: [AdminPermissions.AdminAccess, UsersModule.WritePermission]);
        using HttpClient assigner = await SignInAsync(factory, "assigner@example.test");
        using HttpClient writer = await SignInAsync(factory, "writer@example.test");

        HttpResponseMessage noPermission = await writer.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("one@example.test", "One", [small.Id]), Ct);
        HttpResponseMessage noRoles = await writer.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("two@example.test", "Two", null), Ct);
        HttpResponseMessage notHeld = await assigner.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("three@example.test", "Three", [small.Id, big.Id]), Ct);
        HttpResponseMessage superRole = await assigner.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("four@example.test", "Four", [superAdmin.Id]), Ct);
        HttpResponseMessage allowed = await assigner.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("five@example.test", "Five", [small.Id]), Ct);

        noPermission.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        noRoles.StatusCode.Should().Be(HttpStatusCode.Created);
        notHeld.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(notHeld)).Should().Be(AccessRules.OnlyHeldRoleAssign);
        superRole.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        allowed.StatusCode.Should().Be(HttpStatusCode.Created);
        (await allowed.Content.ReadFromJsonAsync<UserResponse>(Ct))!.Roles.Should().Equal(small.Name);
        sender.Of("admin.invitation").Select(e => e.To).Should().BeEquivalentTo("two@example.test", "five@example.test");
        (await UserExistsAsync(factory, "one@example.test")).Should().BeFalse("a refused invitation creates nobody");
        (await UserExistsAsync(factory, "three@example.test")).Should().BeFalse();
    }

    [Fact]
    public async Task Resend_replaces_the_link_and_revoke_deletes_the_user_only_while_invited_and_rule_R10_applies()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        AdminRole big = await CreateRoleAsync(factory, UsersModule.ReadPermission, UsersModule.DeletePermission);
        await CreateUserAsync(factory, "manager@example.test", "Manager", permissions: [AdminPermissions.AdminAccess, UsersModule.WritePermission, UsersModule.ReadPermission, AccessModule.RolesAssignPermission]);
        Guid accepted = await CreateUserAsync(factory, "accepted@example.test", "Accepted");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        using HttpClient anonymous = NewClient(factory);

        UserResponse plainInvite = (await (await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("plain@example.test", "Plain", null), Ct)).Content.ReadFromJsonAsync<UserResponse>(Ct))!;
        UserResponse bigInvite = (await (await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("powerful@example.test", "Powerful", [big.Id]), Ct)).Content.ReadFromJsonAsync<UserResponse>(Ct))!;
        (string plainId, string firstToken) = CapturingEmailSender.Link(sender.Of("admin.invitation", "plain@example.test").Single());

        // R10: the manager does not hold users.delete.
        foreach (string action in new[] { "invite/resend", "invite/revoke" })
        {
            HttpResponseMessage denied = await manager.PostAsync(Api($"/users/{bigInvite.Id}/{action}"), content: null, Ct);
            denied.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(denied)).Should().Be(UsersModule.ManageOnlyHeld);
        }

        // Someone who accepted already.
        foreach (string action in new[] { "invite/resend", "invite/revoke" })
        {
            HttpResponseMessage already = await admin.PostAsync(Api($"/users/{accepted}/{action}"), content: null, Ct);
            already.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(already)).Should().Be("This user has already accepted the invitation.");
        }

        (await manager.PostAsync(Api($"/users/{plainInvite.Id}/invite/resend"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        sender.Of("admin.invitation", "plain@example.test").Should().HaveCount(2);
        (string _, string secondToken) = CapturingEmailSender.Link(sender.Of("admin.invitation", "plain@example.test")[1]);
        secondToken.Should().NotBe(firstToken);
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(plainId, firstToken), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "earlier links stop working");
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(plainId, secondToken), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await manager.PostAsync(Api($"/users/{plainInvite.Id}/invite/revoke"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.GetAsync(Api("/users/" + plainInvite.Id), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(plainId, secondToken), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PostAsync(Api($"/users/{Guid.NewGuid()}/invite/resend"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---- lifetimes ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Each_kind_of_link_has_its_own_lifetime_counted_by_the_time_provider()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid unconfirmed = await CreateUserAsync(factory, "unconfirmed@example.test", "Unconfirmed", emailConfirmed: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient anonymous = NewClient(factory);
        await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("newbie@example.test", "Newbie Person", null), Ct);
        await admin.PostAsync(Api($"/users/{unconfirmed}/email/send-verification"), content: null, Ct);
        await anonymous.PostAsJsonAsync(Api("/auth/password/forgot"), new ForgotPasswordRequest("admin@example.test"), Ct);
        (string inviteId, string inviteToken) = CapturingEmailSender.Link(sender.Of("admin.invitation").Single());
        (string verifyId, string verifyToken) = CapturingEmailSender.Link(sender.Of("admin.email-verification").Single());
        (string resetId, string resetToken) = CapturingEmailSender.Link(sender.Of("admin.password-reset").Single());

        clock.Advance(TimeSpan.FromMinutes(59));
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(inviteId, inviteToken), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(2)); // 61 minutes: the reset link (60 minutes) is gone, the others live
        HttpResponseMessage expiredReset = await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(resetId, resetToken, NewPassword), Ct);
        expiredReset.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(expiredReset)).Should().Be(InvalidLink);
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(inviteId, inviteToken), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromHours(24)); // 25 hours: the verification link (24 hours) is gone, the invitation (72 hours) lives
        HttpResponseMessage expiredVerify = await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(verifyId, verifyToken), Ct);
        expiredVerify.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(expiredVerify)).Should().Be(InvalidLink);
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(inviteId, inviteToken), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromHours(48)); // 73 hours
        HttpResponseMessage expiredInvite = await anonymous.PostAsJsonAsync(Api("/auth/invitation/accept"), new AcceptInvitationRequest(inviteId, inviteToken, "sunrise-over-the-hills-42"), Ct);
        expiredInvite.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(expiredInvite)).Should().Be(InvalidInvitation);
    }

    [Fact]
    public async Task The_lifetimes_come_from_configuration()
    {
        await using DemoHostFactory factory = await CreateHostAsync(new Dictionary<string, string?>
        {
            ["Admin:Security:InvitationLifetimeHours"] = "1",
            ["Admin:Security:PasswordResetLifetimeMinutes"] = "180",
        });
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient anonymous = NewClient(factory);
        await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("newbie@example.test", "Newbie Person", null), Ct);
        await anonymous.PostAsJsonAsync(Api("/auth/password/forgot"), new ForgotPasswordRequest(AdminEmail), Ct);
        (string inviteId, string inviteToken) = CapturingEmailSender.Link(sender.Of("admin.invitation").Single());
        (string resetId, string resetToken) = CapturingEmailSender.Link(sender.Of("admin.password-reset").Single());

        clock.Advance(TimeSpan.FromMinutes(90));

        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(inviteId, inviteToken), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(resetId, resetToken, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Links_use_the_request_host_when_no_public_base_url_is_set()
    {
        await using DemoHostFactory factory = await CreateHostAsync(new Dictionary<string, string?> { ["Admin:PublicBaseUrl"] = null });
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("newbie@example.test", "Newbie Person", null), Ct);

        sender.Of("admin.invitation").Single().Values["link"].Should().StartWith("http://localhost/admin/accept-invite?user=");
    }

    // ---- forgot and reset password (#60) -----------------------------------------------------------------------------

    [Fact]
    public async Task Forgot_password_answers_every_email_alike_and_only_emails_enabled_users_with_a_password()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "alice@example.test", "Alice");
        Guid disabled = await CreateUserAsync(factory, "disabled@example.test", "Disabled");
        await SetLockoutEndAsync(factory, disabled.ToString(), DateTimeOffset.MaxValue);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("invited@example.test", "Invited", null), Ct); // no password yet
        sender.Clear();
        using HttpClient anonymous = NewClient(factory);

        var answers = new List<(HttpStatusCode Status, string Body)>();
        foreach (string email in new[] { "alice@example.test", "ALICE@example.test", "nobody@example.test", "disabled@example.test", "invited@example.test" })
        {
            HttpResponseMessage response = await anonymous.PostAsJsonAsync(Api("/auth/password/forgot"), new ForgotPasswordRequest(email), Ct);
            answers.Add((response.StatusCode, await response.Content.ReadAsStringAsync(Ct)));
        }

        answers.Should().OnlyContain(a => a.Status == HttpStatusCode.Accepted && a.Body == answers[0].Body, "the answer must not reveal which emails exist");
        sender.Of("admin.password-reset").Select(e => e.To).Should().Equal("alice@example.test", "alice@example.test");
        AdminEmail mail = sender.Of("admin.password-reset")[0];
        mail.Values.Keys.Should().BeEquivalentTo("link", "expiresAt");
        mail.Values["link"].Should().StartWith($"{BaseUrl}/admin/reset-password?user=");
        (await anonymous.PostAsJsonAsync(Api("/auth/password/forgot"), new ForgotPasswordRequest(" "), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Reset_password_changes_it_once_ends_sessions_clears_the_lockout_and_sends_the_alert()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient anonymous = NewClient(factory);
        for (int i = 0; i < 5; i++)
        {
            await anonymous.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", "wrong-password-123"), Ct);
        }

        (await anonymous.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "locked out");
        await anonymous.PostAsJsonAsync(Api("/auth/password/forgot"), new ForgotPasswordRequest("alice@example.test"), Ct);
        (string userId, string token) = CapturingEmailSender.Link(sender.Of("admin.password-reset").Single());
        string stampBefore = await SecurityStampAsync(factory, alice);

        HttpResponseMessage weak = await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(userId, token, "short"), Ct);
        HttpResponseMessage empty = await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(userId, token, ""), Ct);
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(weak)).Should().ContainKey("newPassword");
        (await ErrorsAsync(empty)).Should().ContainKey("newPassword");
        (await SecurityStampAsync(factory, alice)).Should().Be(stampBefore, "a refused password does not use the link up");

        HttpResponseMessage reset = await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(userId, token, NewPassword), Ct);

        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SecurityStampAsync(factory, alice)).Should().NotBe(stampBefore, "every session ends");
        HttpResponseMessage oldPassword = await anonymous.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", Password), Ct);
        oldPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using HttpClient signedIn = await SignInAsync(factory, "alice@example.test", NewPassword); // the lockout is gone
        (await signedIn.GetAsync(Api("/auth/me"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        AdminEmail alert = sender.Of("admin.alert.password-changed").Should().ContainSingle().Subject;
        alert.To.Should().Be("alice@example.test");
        alert.Values.Keys.Should().BeEquivalentTo("time");

        HttpResponseMessage again = await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(userId, token, "yet-another-passphrase-5"), Ct);
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(again)).Should().Be(InvalidLink);
    }

    [Fact]
    public async Task Reset_password_refuses_unknown_users_garbage_other_purposes_and_disabled_users()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test", "Alice", emailConfirmed: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient anonymous = NewClient(factory);
        await admin.PostAsync(Api($"/users/{alice}/email/send-verification"), content: null, Ct);
        await anonymous.PostAsJsonAsync(Api("/auth/password/forgot"), new ForgotPasswordRequest("alice@example.test"), Ct);
        (string userId, string verifyToken) = CapturingEmailSender.Link(sender.Of("admin.email-verification").Single());
        (string _, string resetToken) = CapturingEmailSender.Link(sender.Of("admin.password-reset").Single());

        foreach ((string? id, string? token) in new (string?, string?)[] { (userId, "garbage"), (userId, null), (userId, verifyToken), (Guid.NewGuid().ToString(), resetToken), ("nope", resetToken), (null, resetToken) })
        {
            HttpResponseMessage response = await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(id, token, NewPassword), Ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(response)).Should().Be(InvalidLink);
        }

        // The reset token cannot confirm an email address either.
        (await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(userId, resetToken), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await SetLockoutEndAsync(factory, userId, DateTimeOffset.MaxValue);
        (await anonymous.PostAsJsonAsync(Api("/auth/password/reset"), new ResetPasswordWithTokenRequest(userId, resetToken, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- email verification (#61) ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_user_can_ask_for_a_verification_email_confirm_it_once_and_is_limited_to_three_per_ten_minutes()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "alice@example.test", "Alice", emailConfirmed: false);
        using HttpClient alice = await SignInAsync(factory, "alice@example.test");
        using HttpClient anonymous = NewClient(factory);
        (await alice.GetFromJsonAsync<CurrentUserResponse>(Api("/auth/me"), Ct))!.EmailConfirmed.Should().BeFalse();

        for (int i = 0; i < 3; i++)
        {
            (await alice.PostAsync(Api("/account/email/send-verification"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        HttpResponseMessage limited = await alice.PostAsync(Api("/account/email/send-verification"), content: null, Ct);
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        sender.Of("admin.email-verification", "alice@example.test").Should().HaveCount(3);

        clock.Advance(TimeSpan.FromMinutes(11));
        (await alice.PostAsync(Api("/account/email/send-verification"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        AdminEmail mail = sender.Of("admin.email-verification")[^1];
        mail.To.Should().Be("alice@example.test");
        mail.Values.Keys.Should().BeEquivalentTo("link", "expiresAt");
        mail.Values["link"].Should().StartWith($"{BaseUrl}/admin/confirm-email?user=");
        (string userId, string token) = CapturingEmailSender.Link(mail);

        (await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(userId, token), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await alice.GetFromJsonAsync<CurrentUserResponse>(Api("/auth/me"), Ct))!.EmailConfirmed.Should().BeTrue();

        HttpResponseMessage again = await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(userId, token), Ct);
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(again)).Should().Be(InvalidLink);
        HttpResponseMessage already = await alice.PostAsync(Api("/account/email/send-verification"), content: null, Ct);
        already.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(already)).Should().Be("Your email is already confirmed.");
        (await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(userId, "garbage"), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task An_administrator_can_send_a_verification_email_for_another_user_with_the_same_rules_and_rule_R10()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid plain = await CreateUserAsync(factory, "plain@example.test", "Plain", emailConfirmed: false);
        Guid powerful = await CreateUserAsync(factory, "powerful@example.test", "Powerful", emailConfirmed: false, permissions: [AdminPermissions.AdminAccess, UsersModule.DeletePermission]);
        Guid confirmed = await CreateUserAsync(factory, "confirmed@example.test", "Confirmed");
        await CreateUserAsync(factory, "writer@example.test", "Writer", permissions: [AdminPermissions.AdminAccess, UsersModule.WritePermission]);
        await CreateUserAsync(factory, "reader@example.test", "Reader", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        using HttpClient writer = await SignInAsync(factory, "writer@example.test");
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");

        (await reader.PostAsync(Api($"/users/{plain}/email/send-verification"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage r10 = await writer.PostAsync(Api($"/users/{powerful}/email/send-verification"), content: null, Ct);
        r10.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(r10)).Should().Be(UsersModule.ManageOnlyHeld);
        HttpResponseMessage already = await writer.PostAsync(Api($"/users/{confirmed}/email/send-verification"), content: null, Ct);
        already.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(already)).Should().Be("Your email is already confirmed.");
        (await writer.PostAsync(Api($"/users/{Guid.NewGuid()}/email/send-verification"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        for (int i = 0; i < 3; i++)
        {
            (await writer.PostAsync(Api($"/users/{plain}/email/send-verification"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await writer.PostAsync(Api($"/users/{plain}/email/send-verification"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        sender.Of("admin.email-verification").Should().HaveCount(3).And.OnlyContain(e => e.To == "plain@example.test");
    }

    [Fact]
    public async Task Changing_a_users_email_unconfirms_it_and_mails_the_new_address_and_old_links_stop_working()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test", "Alice", emailConfirmed: false);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient anonymous = NewClient(factory);
        await admin.PostAsync(Api($"/users/{alice}/email/send-verification"), content: null, Ct);
        (string userId, string oldToken) = CapturingEmailSender.Link(sender.Of("admin.email-verification").Single());
        sender.Clear();

        HttpResponseMessage renamed = await admin.PutAsJsonAsync(Api("/users/" + alice), new UpdateUserRequest("ALICE@example.test", "Alice Renamed"), Ct);
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        sender.All.Should().BeEmpty("only the case of the address changed");

        HttpResponseMessage moved = await admin.PutAsJsonAsync(Api("/users/" + alice), new UpdateUserRequest("alice.new@example.test", "Alice Renamed"), Ct);

        moved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await moved.Content.ReadFromJsonAsync<UserResponse>(Ct))!.EmailConfirmed.Should().BeFalse();
        AdminEmail mail = sender.Of("admin.email-verification").Should().ContainSingle().Subject;
        mail.To.Should().Be("alice.new@example.test");
        (string _, string newToken) = CapturingEmailSender.Link(mail);

        (await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(userId, oldToken), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the link sent to the old address cannot confirm the new one");
        (await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(userId, newToken), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // A confirmed user changing the address loses the confirmation; a name-only edit keeps it.
        (await admin.PutAsJsonAsync(Api("/users/" + alice), new UpdateUserRequest("alice.new@example.test", "Alice Again"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<UserResponse>(Api("/users/" + alice), Ct))!.EmailConfirmed.Should().BeTrue();
        sender.Of("admin.email-verification").Should().ContainSingle();
    }

    [Fact]
    public async Task Changing_the_email_of_an_invited_user_sends_a_new_invitation_instead()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient anonymous = NewClient(factory);
        UserResponse invited = (await (await admin.PostAsJsonAsync(Api("/users/invite"), new InviteUserRequest("typo@example.test", "Newbie Person", null), Ct)).Content.ReadFromJsonAsync<UserResponse>(Ct))!;
        (string userId, string oldToken) = CapturingEmailSender.Link(sender.Of("admin.invitation").Single());

        (await admin.PutAsJsonAsync(Api("/users/" + invited.Id), new UpdateUserRequest("fixed@example.test", "Newbie Person"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        sender.Of("admin.email-verification").Should().BeEmpty();
        AdminEmail mail = sender.Of("admin.invitation")[^1];
        mail.To.Should().Be("fixed@example.test");
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(userId, oldToken), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (string _, string newToken) = CapturingEmailSender.Link(mail);
        (await anonymous.PostAsJsonAsync(Api("/auth/invitation/check"), new InvitationCheckRequest(userId, newToken), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Require_confirmed_email_refuses_unconfirmed_users_and_mails_a_new_link_within_the_limit()
    {
        await using DemoHostFactory factory = await CreateHostAsync(new Dictionary<string, string?> { ["Admin:Security:RequireConfirmedEmail"] = "true" });
        await CreateUserAsync(factory, "alice@example.test", "Alice", emailConfirmed: false);
        using HttpClient anonymous = NewClient(factory);

        HttpResponseMessage wrong = await anonymous.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", "wrong-password-123"), Ct);
        (await DetailAsync(wrong)).Should().Be("Invalid email or password.");
        sender.All.Should().BeEmpty("a wrong password reveals nothing and sends nothing");

        for (int i = 0; i < 4; i++)
        {
            HttpResponseMessage refused = await anonymous.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", Password), Ct);
            refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await DetailAsync(refused)).Should().Be("Confirm your email address first. We sent you a new link.");
        }

        sender.Of("admin.email-verification", "alice@example.test").Should().HaveCount(3, "the per-user limit still applies");
        (await anonymous.GetAsync(Api("/auth/me"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (string userId, string token) = CapturingEmailSender.Link(sender.Of("admin.email-verification")[0]);
        (await anonymous.PostAsJsonAsync(Api("/auth/email/confirm"), new ConfirmEmailRequest(userId, token), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        using HttpClient signedIn = await SignInAsync(factory, "alice@example.test");
        (await signedIn.GetAsync(Api("/auth/me"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await admin.GetAsync(Api("/auth/me"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Without_the_option_unconfirmed_users_sign_in()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "alice@example.test", "Alice", emailConfirmed: false);

        using HttpClient alice = await SignInAsync(factory, "alice@example.test");

        (await alice.GetAsync(Api("/auth/me"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        sender.Of("admin.email-verification").Should().BeEmpty();
    }

    // ---- security alerts (#62) ---------------------------------------------------------------------------------------

    [Fact]
    public async Task A_sign_in_from_a_new_browser_alerts_and_the_known_devices_are_kept_hashed()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test", "Alice");
        const string userAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        using HttpClient first = NewClient(factory);
        first.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        HttpResponseMessage firstLogin = await first.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", Password), Ct);
        string deviceCookie = firstLogin.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(".AtyaAdmin.Device=", StringComparison.Ordinal));
        string deviceId = deviceCookie[".AtyaAdmin.Device=".Length..].Split(';')[0];
        deviceCookie.Should().ContainEquivalentOf("httponly").And.ContainEquivalentOf("samesite=strict").And.NotContainEquivalentOf("secure");
        deviceCookie.Should().ContainEquivalentOf("expires=");

        sender.Of("admin.alert.new-sign-in").Should().BeEmpty("the first sign-in of a user does not alert");
        await first.PostAsync(Api("/auth/logout"), content: null, Ct);
        (await first.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", Password), Ct)).EnsureSuccessStatusCode();
        sender.Of("admin.alert.new-sign-in").Should().BeEmpty("the same browser is known");

        using HttpClient second = NewClient(factory);
        second.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        (await second.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", Password), Ct)).EnsureSuccessStatusCode();

        AdminEmail alert = sender.Of("admin.alert.new-sign-in").Should().ContainSingle().Subject;
        alert.To.Should().Be("alice@example.test");
        alert.Values.Keys.Should().BeEquivalentTo("time", "ip", "browser");
        alert.Values["browser"].Should().Be("Chrome on Windows");
        alert.Values["time"].Should().EndWith("UTC");

        string stored = (await KnownDevicesAsync(factory, alice))!;
        stored.Should().NotContain(deviceId, "only hashes are stored");
        stored.Split(',').Should().HaveCount(2).And.OnlyContain(h => Regex.IsMatch(h, "^[0-9a-f]{64}$"));
    }

    [Fact]
    public async Task At_most_twenty_known_devices_are_kept()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test", "Alice");

        for (int i = 0; i < 23; i++)
        {
            using HttpClient client = NewClient(factory);
            (await client.PostAsJsonAsync(Api("/auth/login"), new LoginRequest("alice@example.test", Password), Ct)).EnsureSuccessStatusCode();
        }

        (await KnownDevicesAsync(factory, alice))!.Split(',').Should().HaveCount(20);
        sender.Of("admin.alert.new-sign-in").Should().HaveCount(22);
    }

    [Fact]
    public async Task The_alert_switches_turn_the_new_sign_in_alert_off()
    {
        await using DemoHostFactory factory = await CreateHostAsync(configure: services => services.Replace(ServiceDescriptor.Singleton<IAdminSettings>(
            provider => new SwitchedSettings(provider.GetRequiredService<DatabaseAdminSettings>(), ("email.alerts.new-sign-in", false), ("email.alerts.passkeys", false)))));
        await CreateUserAsync(factory, "alice@example.test", "Alice");

        using HttpClient one = await SignInAsync(factory, "alice@example.test");
        using HttpClient two = await SignInAsync(factory, "alice@example.test");

        sender.Of("admin.alert.new-sign-in").Should().BeEmpty();
    }

    [Fact]
    public async Task Changing_the_password_two_factor_and_recovery_codes_alert_the_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient alice = await SignInAsync(factory, "alice@example.test");

        (await alice.PostAsJsonAsync(Api("/account/change-password"), new ChangePasswordRequest(Password, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        AdminEmail changed = sender.Of("admin.alert.password-changed").Should().ContainSingle().Subject;
        changed.To.Should().Be("alice@example.test");

        TwoFactorSetupResponse setup = (await (await alice.PostAsync(Api("/account/two-factor/setup"), content: null, Ct)).Content.ReadFromJsonAsync<TwoFactorSetupResponse>(Ct))!;
        (await alice.PostAsJsonAsync(Api("/account/two-factor/enable"), new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        AdminEmail on = sender.Of("admin.alert.two-factor-changed").Should().ContainSingle().Subject;
        on.Values["state"].Should().Be("turned on");
        on.Values.Keys.Should().BeEquivalentTo("state", "time");

        (await alice.PostAsJsonAsync(Api("/account/two-factor/recovery-codes"), new TwoFactorPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        sender.Of("admin.alert.recovery-codes").Should().ContainSingle().Which.To.Should().Be("alice@example.test");

        (await alice.PostAsJsonAsync(Api("/account/two-factor/disable"), new TwoFactorPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        sender.Of("admin.alert.two-factor-changed").Select(e => e.Values["state"]).Should().Equal("turned on", "turned off");
    }

    [Fact]
    public async Task Administrator_actions_alert_the_user_a_password_reset_a_disable_two_factor_turned_off_and_a_removed_passkey()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test", "Alice");
        byte[] credentialId = await SeedPasskeyAsync(factory, "alice@example.test", "Work laptop");
        await EnableTwoFactorInDatabaseAsync(factory, alice);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await admin.PostAsJsonAsync(Api($"/users/{alice}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        sender.Of("admin.alert.password-changed", "alice@example.test").Should().ContainSingle();

        string stamp = (await admin.GetFromJsonAsync<UserAccount>(Api($"/users/{alice}/account"), Ct))!.ConcurrencyStamp;
        HttpResponseMessage off = await admin.PutAsJsonAsync(Api($"/users/{alice}/account"), new UpdateAccountRequest(stamp, true, null, false, false, true, null, 0), Ct);
        off.StatusCode.Should().Be(HttpStatusCode.OK);
        sender.Of("admin.alert.two-factor-changed", "alice@example.test").Should().ContainSingle().Which.Values["state"].Should().Be("turned off");

        string passkeyId = Base64Url(credentialId);
        (await admin.DeleteAsync(Api($"/users/{alice}/passkeys/{passkeyId}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        AdminEmail passkey = sender.Of("admin.alert.passkey-changed", "alice@example.test").Should().ContainSingle().Subject;
        passkey.Values["action"].Should().Be("removed");
        passkey.Values["name"].Should().Be("Work laptop");
        passkey.Values.Keys.Should().BeEquivalentTo("action", "name", "time");

        (await admin.PostAsync(Api($"/users/{alice}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PostAsync(Api($"/users/{alice}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        sender.Of("admin.alert.account-disabled", "alice@example.test").Should().ContainSingle("only the change alerts").Which.Values.Keys.Should().BeEquivalentTo("time");
    }

    [Fact]
    public async Task A_user_removing_their_own_passkey_alerts_unless_the_switch_is_off()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "alice@example.test", "Alice");
        byte[] credentialId = await SeedPasskeyAsync(factory, "alice@example.test", "Phone");
        using HttpClient alice = await SignInAsync(factory, "alice@example.test");

        (await alice.DeleteAsync(Api("/account/passkeys/" + Base64Url(credentialId)), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        sender.Of("admin.alert.passkey-changed").Should().ContainSingle().Which.Values["name"].Should().Be("Phone");

        await using DemoHostFactory switchedOff = await CreateHostAsync(configure: services => services.Replace(ServiceDescriptor.Singleton<IAdminSettings>(
            provider => new SwitchedSettings(provider.GetRequiredService<DatabaseAdminSettings>(), ("email.alerts.passkeys", false)))));
        sender.Clear();
        await CreateUserAsync(switchedOff, "bob@example.test", "Bob");
        byte[] bobKey = await SeedPasskeyAsync(switchedOff, "bob@example.test", "Key");
        using HttpClient bob = await SignInAsync(switchedOff, "bob@example.test");
        (await bob.DeleteAsync(Api("/account/passkeys/" + Base64Url(bobKey)), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        sender.Of("admin.alert.passkey-changed").Should().BeEmpty();
    }

    // ---- rate limit --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_anonymous_email_flows_share_the_sign_in_rate_limit()
    {
        await using DemoHostFactory factory = await CreateHostAsync(new Dictionary<string, string?> { ["Admin:Security:LoginRateLimit:PermitLimit"] = "3" });
        using HttpClient anonymous = NewClient(factory);

        for (int i = 0; i < 3; i++)
        {
            (await anonymous.PostAsJsonAsync(Api("/auth/password/forgot"), new ForgotPasswordRequest("nobody@example.test"), Ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        }

        foreach (string path in new[] { "/auth/password/forgot", "/auth/password/reset", "/auth/invitation/check", "/auth/invitation/accept", "/auth/email/confirm", "/auth/login" })
        {
            HttpResponseMessage limited = await anonymous.PostAsJsonAsync(Api(path), new { email = "nobody@example.test" }, Ct);
            limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, path);
        }
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------

    private async Task<DemoHostFactory> CreateHostAsync(Dictionary<string, string?>? extra = null, Action<IServiceCollection>? configure = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
            ["Admin:PublicBaseUrl"] = BaseUrl,
        };
        foreach ((string key, string? value) in extra ?? [])
        {
            settings[key] = value;
        }

        return new DemoHostFactory(
            await postgres.CreateDatabaseAsync(),
            settings,
            configureServices: services =>
            {
                services.RemoveAll<IAdminEmailSender>();
                services.AddSingleton<IAdminEmailSender>(sender);
                services.AddSingleton<TimeProvider>(clock);
                configure?.Invoke(services);
            });
    }

    private static HttpClient NewClient(WebApplicationFactory<Program> factory)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        return client;
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email, string password = Password)
    {
        HttpClient client = NewClient(factory);
        (await client.PostAsJsonAsync(Api("/auth/login"), new LoginRequest(email, password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("detail").GetString();
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task<Guid> CreateUserAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string displayName,
        bool emailConfirmed = true,
        string[]? permissions = null)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = emailConfirmed,
            DisplayName = displayName,
            CreatedAt = DateTimeOffset.UtcNow,
            LockoutEnabled = true,
        };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        if (permissions is { Length: > 0 })
        {
            var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            foreach (string permission in permissions)
            {
                await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
            }

            (await users.AddToRoleAsync(user, role.Name!)).Succeeded.Should().BeTrue();
        }

        return user.Id;
    }

    private static async Task<AdminRole> CreateRoleAsync(WebApplicationFactory<Program> factory, params string[] permissions)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
        (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
        foreach (string permission in permissions)
        {
            await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
        }

        return role;
    }

    private static async Task<AdminRole> FindRoleAsync(WebApplicationFactory<Program> factory, string name)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>().FindByNameAsync(name))!;
    }

    private static async Task<Guid> IdOfAsync(WebApplicationFactory<Program> factory, string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>().FindByEmailAsync(email))!.Id;
    }

    private static async Task<bool> UserExistsAsync(WebApplicationFactory<Program> factory, string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>().FindByEmailAsync(email) is not null;
    }

    private static async Task SetLockoutEndAsync(WebApplicationFactory<Program> factory, string userId, DateTimeOffset end)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId))!;
        user.LockoutEnabled = true;
        user.LockoutEnd = end;
        (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
    }

    private static async Task EnableTwoFactorInDatabaseAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        (await users.SetTwoFactorEnabledAsync(user, true)).Succeeded.Should().BeTrue();
    }

    private static async Task<string> SecurityStampAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>().FindByIdAsync(userId.ToString()))!.SecurityStamp!;
    }

    private static async Task<string?> KnownDevicesAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        return await users.GetAuthenticationTokenAsync((await users.FindByIdAsync(userId.ToString()))!, "AtyaAdmin", "known-devices");
    }

    private static async Task<byte[]> SeedPasskeyAsync(WebApplicationFactory<Program> factory, string email, string name)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByEmailAsync(email))!;
        byte[] credentialId = RandomNumberGenerator.GetBytes(32);
        var passkey = new UserPasskeyInfo(
            credentialId,
            RandomNumberGenerator.GetBytes(77),
            DateTimeOffset.UtcNow,
            0,
            ["internal"],
            isUserVerified: true,
            isBackupEligible: false,
            isBackedUp: false,
            RandomNumberGenerator.GetBytes(32),
            RandomNumberGenerator.GetBytes(32))
        {
            Name = name,
        };
        (await users.AddOrUpdatePasskeyAsync(user, passkey)).Succeeded.Should().BeTrue();
        return credentialId;
    }

    /// <summary>Answers the given switches itself and everything else from the real settings.</summary>
    private sealed class SwitchedSettings(IAdminSettings inner, params (string Key, bool Value)[] switches) : IAdminSettings
    {
        public ValueTask<T> GetAsync<T>(string key, CancellationToken cancellationToken = default)
        {
            foreach ((string switchKey, bool value) in switches)
            {
                if (key == switchKey)
                {
                    return ValueTask.FromResult((T)(object)value);
                }
            }

            return inner.GetAsync<T>(key, cancellationToken);
        }
    }
}
