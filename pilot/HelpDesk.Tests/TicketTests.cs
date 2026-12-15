using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atya.Admin;
using Atya.Admin.Audit;
using Atya.Admin.Email;
using Atya.Admin.Settings;
using Xunit;
using static HelpDesk.Tests.Api;

namespace HelpDesk.Tests;

public sealed class TicketTests(HelpDeskApp app)
{
    private const string Read = "helpdesk.read";
    private const string Work = "helpdesk.work";
    private const string Manage = "helpdesk.manage";

    private static string Marker() => Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task A_new_ticket_gets_the_next_number_and_the_due_date_of_the_setting()
    {
        using HttpClient admin = await app.SignInAsAdminAsync();
        JsonElement first = await admin.TicketAsync(await admin.CreateTicketAsync("First"));
        Assert.Equal(TimeSpan.FromHours(24), Due(first));

        await SetSlaHoursAsync(admin, 48);
        try
        {
            JsonElement second = await admin.TicketAsync(await admin.CreateTicketAsync("Second"));
            Assert.Equal(TimeSpan.FromHours(48), Due(second));
            Assert.True(second.GetProperty("number").GetInt32() > first.GetProperty("number").GetInt32());
            Assert.Equal("open", second.GetProperty("status").GetString());
        }
        finally
        {
            await SetSlaHoursAsync(admin, 24);
        }

        static TimeSpan Due(JsonElement t) =>
            t.GetProperty("dueAt").GetDateTimeOffset() - t.GetProperty("createdAt").GetDateTimeOffset();
    }

    [Fact]
    public async Task The_list_searches_filters_and_sorts()
    {
        TestUser worker = await app.CreateUserAsync(Read, Work);
        string mark = Marker();
        Guid low = await worker.Client.CreateTicketAsync($"{mark} low", "low");
        Guid urgent = await worker.Client.CreateTicketAsync($"{mark} urgent", "urgent");
        Guid resolved = await worker.Client.CreateTicketAsync($"{mark} resolved");
        Assert.Equal(HttpStatusCode.NoContent, await worker.Client.ActAsync(resolved, "resolve"));
        Assert.Equal(HttpStatusCode.NoContent, await worker.Client.ActAsync(urgent, "assign-to-me"));

        string search = $"search={mark}";
        // Updated, newest first.
        Assert.Equal([$"{mark} urgent", $"{mark} resolved", $"{mark} low"], await worker.Client.TitlesAsync(search));
        Assert.Equal([$"{mark} resolved"], await worker.Client.TitlesAsync($"{search}&status=resolved"));
        Assert.Equal([$"{mark} urgent"], await worker.Client.TitlesAsync($"{search}&status=in-progress"));
        Assert.Equal([$"{mark} low"], await worker.Client.TitlesAsync($"{search}&priority=low"));
        Assert.Equal([$"{mark} urgent"], await worker.Client.TitlesAsync($"{search}&assignedToMe=true"));
        Assert.Equal(2, (await worker.Client.TitlesAsync($"{search}&assignedToMe=false")).Length);
        Assert.Equal([$"{mark} low", $"{mark} resolved", $"{mark} urgent"],
            await worker.Client.TitlesAsync($"{search}&sort=priority&dir=asc"));

        int number = (await worker.Client.TicketAsync(low)).GetProperty("number").GetInt32();
        foreach (string term in new[] { $"HD-{number}", number.ToString(System.Globalization.CultureInfo.InvariantCulture) })
        {
            JsonElement found = await worker.Client.GetJsonAsync($"{TicketsUrl}?search={term}");
            Assert.Contains(found.GetProperty("items").EnumerateArray(), t => t.GetProperty("number").GetInt32() == number);
        }

        Assert.Equal(1, (await worker.Client.GetJsonAsync($"{TicketsUrl}?{search}&pageSize=1&page=2")).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Status_actions_answer_409_when_the_status_does_not_allow_them()
    {
        using HttpClient admin = await app.SignInAsAdminAsync();
        Guid id = await admin.CreateTicketAsync("Status");

        Assert.Equal("Only a resolved or closed ticket can be reopened.", await admin.RefusedAsync(id, "reopen"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "assign-to-me"));
        await admin.RefusedAsync(id, "assign-to-me");

        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "resolve"));
        JsonElement resolved = await admin.TicketAsync(id);
        Assert.Equal("resolved", resolved.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, resolved.GetProperty("resolvedAt").ValueKind);
        await admin.RefusedAsync(id, "resolve");
        await admin.RefusedAsync(id, "assign-to-me");

        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "reopen"));
        JsonElement reopened = await admin.TicketAsync(id);
        Assert.Equal("in-progress", reopened.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("resolvedAt").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "close"));
        await admin.RefusedAsync(id, "close");
        await admin.RefusedAsync(id, "resolve");
        await admin.RefusedAsync(id, "assign-to-me");
        using HttpResponseMessage reassign = await admin.EditAsync(id, "Status", null);
        Assert.Equal(HttpStatusCode.Conflict, reassign.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "reopen"));
    }

    [Fact]
    public async Task Each_permission_opens_only_its_own_endpoints()
    {
        TestUser nobody = await app.CreateUserAsync();
        TestUser reader = await app.CreateUserAsync(Read);
        TestUser worker = await app.CreateUserAsync(Read, Work);
        TestUser manager = await app.CreateUserAsync(Read, Work, Manage);
        TestUser colleague = await app.CreateUserAsync(Read, Work);
        Guid id = await worker.Client.CreateTicketAsync("Permissions");

        using HttpResponseMessage list = await nobody.Client.GetAsync(new Uri(TicketsUrl, UriKind.Relative), Cancel);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        await reader.Client.TicketAsync(id);
        using HttpResponseMessage create = await reader.Client.PostAsJsonAsync(TicketsUrl, new { title = "x", description = "x", priority = "low" }, Cancel);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await reader.Client.ActAsync(id, "assign-to-me"));
        Assert.Equal(HttpStatusCode.Forbidden, await reader.Client.ActAsync(id, "resolve"));
        Assert.Equal(HttpStatusCode.Forbidden, await reader.Client.ActAsync(id, "reopen"));
        Assert.Equal(HttpStatusCode.Forbidden, await reader.Client.CommentAsync(id, "x"));
        using HttpResponseMessage edit = await reader.Client.EditAsync(id, "x", null);
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, await worker.Client.ActAsync(id, "close"));
        using HttpResponseMessage others = await worker.Client.EditAsync(id, "Permissions", manager.Id);
        Assert.Equal(HttpStatusCode.Forbidden, others.StatusCode);
        using HttpResponseMessage own = await worker.Client.EditAsync(id, "Permissions", worker.Id);
        Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);

        using HttpResponseMessage byManager = await manager.Client.EditAsync(id, "Permissions", colleague.Id);
        Assert.Equal(HttpStatusCode.NoContent, byManager.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await manager.Client.ActAsync(id, "close"));
    }

    [Fact]
    public async Task Assigning_someone_else_by_email_sends_them_the_template()
    {
        TestUser manager = await app.CreateUserAsync(Read, Work, Manage);
        TestUser colleague = await app.CreateUserAsync(Read, Work);
        Guid id = await manager.Client.CreateTicketAsync("Broken chair");

        using HttpResponseMessage response = await manager.Client.EditAsync(id, "Broken chair", colleague.Id);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        AdminEmail email = Assert.Single(app.Emails.To(colleague.Email));
        int number = (await manager.Client.TicketAsync(id)).GetProperty("number").GetInt32();
        Assert.Equal(colleague.Name, email.ToName);
        Assert.Equal($"HD-{number}", email.Values["ticketNumber"]);
        Assert.Equal("Broken chair", email.Values["title"]);
        Assert.Equal($"{HelpDeskApp.PublicBaseUrl}/admin/tickets/{id}", email.Values["link"]);

        // Saving again without a change of assignee sends nothing more.
        using HttpResponseMessage again = await manager.Client.EditAsync(id, "Broken chair", colleague.Id);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Single(app.Emails.To(colleague.Email));
    }

    [Fact]
    public async Task Assigning_yourself_sends_nothing()
    {
        TestUser worker = await app.CreateUserAsync(Read, Work);
        Guid byButton = await worker.Client.CreateTicketAsync("Mine by button");
        Guid byForm = await worker.Client.CreateTicketAsync("Mine by form");

        Assert.Equal(HttpStatusCode.NoContent, await worker.Client.ActAsync(byButton, "assign-to-me"));
        using HttpResponseMessage response = await worker.Client.EditAsync(byForm, "Mine by form", worker.Id);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.Empty(app.Emails.To(worker.Email));
    }

    [Fact]
    public async Task An_assignee_who_cannot_work_on_tickets_marks_the_field()
    {
        using HttpClient admin = await app.SignInAsAdminAsync();
        TestUser reader = await app.CreateUserAsync(Read);
        TestUser disabled = await app.CreateUserAsync(Read, Work);
        Guid id = await admin.CreateTicketAsync("Wrong assignee");
        using HttpResponseMessage disable = await admin.PostAsync(new Uri($"/api/admin/users/{disabled.Id}/disable", UriKind.Relative), null, Cancel);
        Assert.True(disable.IsSuccessStatusCode, await disable.Content.ReadAsStringAsync(Cancel));

        foreach (Guid assignee in new[] { Guid.NewGuid(), reader.Id, disabled.Id })
        {
            using HttpResponseMessage response = await admin.EditAsync(id, "Wrong assignee", assignee);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
            Assert.True(problem.GetProperty("errors").TryGetProperty("assigneeId", out _));
        }
    }

    [Fact]
    public async Task The_user_picker_offers_only_active_users_who_can_work()
    {
        TestUser worker = await app.CreateUserAsync(Read, Work);
        TestUser reader = await app.CreateUserAsync(Read);
        using HttpClient admin = await app.SignInAsAdminAsync();

        string Ids(JsonElement users) => string.Join(',', users.EnumerateArray().Select(u => u.GetProperty("id").GetGuid()));
        Assert.Contains(worker.Id.ToString(), Ids(await admin.GetJsonAsync($"/api/admin/users/lookup?search={worker.Email}&permission=helpdesk.work")));
        Assert.DoesNotContain(reader.Id.ToString(), Ids(await admin.GetJsonAsync($"/api/admin/users/lookup?search={reader.Email}&permission=helpdesk.work")));
        Assert.Contains(reader.Id.ToString(), Ids(await admin.GetJsonAsync($"/api/admin/users/lookup?search={reader.Email}")));
    }

    [Fact]
    public async Task The_detail_says_which_buttons_to_show()
    {
        using HttpClient admin = await app.SignInAsAdminAsync();
        Guid id = await admin.CreateTicketAsync("Buttons");

        Assert.Equal((true, true, false, true), Flags(await admin.TicketAsync(id)));
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "assign-to-me"));
        Assert.Equal((false, true, false, true), Flags(await admin.TicketAsync(id)));
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "resolve"));
        Assert.Equal((false, false, true, true), Flags(await admin.TicketAsync(id)));
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "close"));
        Assert.Equal((false, false, true, false), Flags(await admin.TicketAsync(id)));

        static (bool, bool, bool, bool) Flags(JsonElement t) =>
            (t.GetProperty("canAssignToMe").GetBoolean(), t.GetProperty("canResolve").GetBoolean(),
             t.GetProperty("canReopen").GetBoolean(), t.GetProperty("canClose").GetBoolean());
    }

    [Fact]
    public async Task The_platform_accepts_the_values_of_the_assignment_email()
    {
        // The fake sender checks nothing, so this host keeps the real one. Without SMTP it logs the email as skipped.
        TestUser colleague = await app.CreateUserAsync(Read, Work);
        await using var host = app.CreateHost(sender: null);
        using HttpClient admin = await app.SignInAsAdminAsync(host);
        Guid id = await admin.CreateTicketAsync("Real sender");

        using HttpResponseMessage response = await admin.EditAsync(id, "Real sender", colleague.Id);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        JsonElement deliveries = await admin.GetJsonAsync(
            $"/api/admin/email/deliveries?template=helpdesk.ticket-assigned&search={colleague.Email}");
        JsonElement delivery = Assert.Single(deliveries.GetProperty("items").EnumerateArray().ToArray());
        Assert.Equal("skipped", delivery.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Comments_are_listed_newest_first()
    {
        using HttpClient admin = await app.SignInAsAdminAsync();
        Guid id = await admin.CreateTicketAsync("Comments");

        Assert.Equal(HttpStatusCode.NoContent, await admin.CommentAsync(id, "first"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.CommentAsync(id, "second"));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.CommentAsync(id, "   "));

        JsonElement page = await admin.GetJsonAsync($"{TicketsUrl}/{id}/comments");
        Assert.Equal(["second", "first"], page.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("body").GetString()!));
        Assert.Equal("Administrator", page.GetProperty("items")[0].GetProperty("authorName").GetString());
    }

    [Fact]
    public async Task Every_write_is_in_the_audit_log_with_the_ticket_as_target()
    {
        using HttpClient admin = await app.SignInAsAdminAsync();
        Guid id = await admin.CreateTicketAsync("Audit");
        using HttpResponseMessage edit = await admin.EditAsync(id, "Audit, edited", null);
        Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "assign-to-me"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.CommentAsync(id, "noted"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "resolve"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "reopen"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.ActAsync(id, "close"));
        await admin.RefusedAsync(id, "close");
        string reference = $"HD-{(await admin.TicketAsync(id)).GetProperty("number").GetInt32()}";

        AdminPagedResult<AuditEntryResponse> log = (await admin.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>("/api/admin/audit?pageSize=100", Cancel))!;
        AuditEntryResponse[] entries = [.. log.Items.Where(e => e.TargetId == id.ToString()).OrderBy(e => e.Id)];

        Assert.Equal(
            [
                "helpdesk.tickets.create", "helpdesk.tickets.update", "helpdesk.tickets.assign", "helpdesk.comments.add",
                "helpdesk.tickets.resolve", "helpdesk.tickets.reopen", "helpdesk.tickets.close", "helpdesk.tickets.close",
            ],
            entries.Select(e => e.Action));
        Assert.All(entries, e => Assert.Equal(("ticket", reference), (e.TargetType, e.TargetLabel)));
        Assert.Equal(409, entries[^1].StatusCode);
    }

    private static async Task SetSlaHoursAsync(HttpClient admin, int hours)
    {
        const string key = "helpdesk.sla.hours";
        SettingResponse[] settings = (await admin.GetFromJsonAsync<SettingResponse[]>("/api/admin/settings", Cancel))!;
        SettingResponse setting = settings.Single(s => s.Key == key);
        using HttpResponseMessage response = await admin.PutAsJsonAsync(
            $"/api/admin/settings/{key}", new SaveSettingRequest(JsonSerializer.SerializeToElement(hours), setting.Version), Cancel);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Cancel));
    }
}
