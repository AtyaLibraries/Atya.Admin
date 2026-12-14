using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class ProfileFieldEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string DemoModuleId = "demo";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    // The demo host declares demo.department (Choice, list, Admin), demo.time-zone (Text, Admin+User) and demo.start-date (Date, Admin).
    // These extra fields cover the other types and the editor rules; they are added to the manifest the way a test module would declare them.
    private static readonly ProfileFieldDefinition[] ExtraFields =
    [
        new("demo.team-size", "Team size", ProfileFieldType.Number, Min: 1, Max: 100, EditableBy: ProfileFieldEditors.AdminAndUser, ShowInList: true, Order: 40),
        new("demo.cap", "Cap", ProfileFieldType.Number, Max: 10, Order: 41),
        new("demo.floor", "Floor", ProfileFieldType.Number, Min: 5, Order: 42),
        new("demo.remote", "Remote", ProfileFieldType.Boolean, ShowInList: true, Order: 50),
        new("demo.badge", "Badge", ProfileFieldType.Text, Required: true, MaxLength: 5, EditableBy: ProfileFieldEditors.AdminAndUser, ShowInList: true, Order: 60),
        new("demo.shift", "Shift", ProfileFieldType.Choice, Required: true, Options: ["Day", "Night"], EditableBy: ProfileFieldEditors.User, Order: 70),
        new("demo.birthday", "Birthday", ProfileFieldType.Date, EditableBy: ProfileFieldEditors.AdminAndUser, ShowInList: true, Order: 80),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path = "") => new("/api/admin/users" + path, UriKind.Relative);

    [Fact]
    public async Task Definitions_are_listed_with_the_contract_shape()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        using JsonDocument document = JsonDocument.Parse(await admin.GetStringAsync(Url("/profile-fields"), Ct));
        JsonElement[] fields = document.RootElement.EnumerateArray().ToArray();

        fields.Select(f => f.GetProperty("key").GetString()).Should().Equal(
            "demo.department", "demo.time-zone", "demo.start-date", "demo.team-size", "demo.cap", "demo.floor", "demo.remote", "demo.badge", "demo.shift", "demo.birthday");
        JsonElement department = fields[0];
        department.GetProperty("label").GetString().Should().Be("Department");
        department.GetProperty("type").GetString().Should().Be("choice");
        department.GetProperty("required").GetBoolean().Should().BeFalse();
        department.GetProperty("options").EnumerateArray().Select(o => o.GetString()).Should().Equal("Engineering", "Sales", "Support", "Finance", "Operations");
        department.GetProperty("editableBy").EnumerateArray().Select(o => o.GetString()).Should().Equal("admin");
        department.GetProperty("showInList").GetBoolean().Should().BeTrue();
        department.GetProperty("order").GetInt32().Should().Be(10);
        fields[1].GetProperty("maxLength").GetInt32().Should().Be(64);
        fields[1].GetProperty("description").GetString().Should().Be("For example Europe/Berlin");
        fields[1].GetProperty("editableBy").EnumerateArray().Select(o => o.GetString()).Should().Equal("admin", "user");
        fields[2].GetProperty("type").GetString().Should().Be("date");
        fields[3].GetProperty("min").GetDecimal().Should().Be(1);
        fields[3].GetProperty("max").GetDecimal().Should().Be(100);
        fields[6].GetProperty("type").GetString().Should().Be("boolean");
        fields[8].GetProperty("editableBy").EnumerateArray().Select(o => o.GetString()).Should().Equal("user");
    }

    [Fact]
    public async Task Valid_values_of_every_type_are_saved_and_returned()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid user = await CreateUserAsync(factory, "alice@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage put = await PutAsync(admin, user, Values(
            ("demo.department", "Sales"),
            ("demo.time-zone", "  Europe/Berlin "),
            ("demo.start-date", "2024-02-29"),
            ("demo.team-size", 12.5),
            ("demo.remote", true),
            ("demo.badge", "AB-1"),
            ("demo.birthday", "1990-12-31")));

        put.StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (JsonElement values in new[] { await ValuesAsync(put), await ValuesAsync(await admin.GetAsync(Url($"/{user}/profile"), Ct)) })
        {
            values.GetProperty("demo.department").GetString().Should().Be("Sales");
            values.GetProperty("demo.time-zone").GetString().Should().Be("Europe/Berlin", "text is trimmed");
            values.GetProperty("demo.start-date").GetString().Should().Be("2024-02-29");
            values.GetProperty("demo.team-size").GetDecimal().Should().Be(12.5m);
            values.GetProperty("demo.team-size").ValueKind.Should().Be(JsonValueKind.Number);
            values.GetProperty("demo.remote").GetBoolean().Should().BeTrue();
            values.GetProperty("demo.badge").GetString().Should().Be("AB-1");
            values.GetProperty("demo.birthday").GetString().Should().Be("1990-12-31");
            values.TryGetProperty("demo.cap", out _).Should().BeFalse("fields without a value are not returned");
        }

        // false is a value, not "empty".
        JsonElement withFalse = await ValuesAsync(await PutAsync(admin, user, Values(("demo.remote", false))));
        withFalse.GetProperty("demo.remote").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Every_validation_message_is_keyed_by_the_field()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid user = await CreateUserAsync(factory, "alice@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (string Key, object? Value, string Message)[] cases =
        [
            ("demo.badge", null, "Badge is required."),
            ("demo.badge", "   ", "Badge is required."),
            ("demo.badge", "toolong", "Badge must be at most 5 characters."),
            ("demo.time-zone", new string('x', 65), "Time zone must be at most 64 characters."),
            ("demo.team-size", 0, "Team size must be between 1 and 100."),
            ("demo.team-size", 101, "Team size must be between 1 and 100."),
            ("demo.cap", 11, "Cap must be at most 10."),
            ("demo.floor", 4, "Floor must be at least 5."),
            ("demo.team-size", "ten", "Team size must be a number."),
            ("demo.start-date", "31/12/2024", "Start date must be a date."),
            ("demo.start-date", "2024-02-30", "Start date must be a date."),
            ("demo.start-date", "2024-2-3", "Start date must be a date."),
            ("demo.department", "Marketing", "Department must be one of the listed options."),
            ("demo.nope", "x", "Unknown field."),
            ("demo.shift", "Day", "This field can't be changed here."),
        ];

        foreach ((string key, object? value, string message) in cases)
        {
            HttpResponseMessage response = await PutAsync(admin, user, Values((key, value)));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, key);
            (await ErrorsAsync(response))[key].Should().Equal(message);
        }

        // Nothing is saved when any value is invalid, and only the invalid key is reported.
        HttpResponseMessage mixed = await PutAsync(admin, user, Values(("demo.department", "Sales"), ("demo.badge", "toolong")));
        (await ErrorsAsync(mixed)).Keys.Should().BeEquivalentTo(["demo.badge"]);
        (await ValuesAsync(await admin.GetAsync(Url($"/{user}/profile"), Ct))).EnumerateObject().Should().BeEmpty();
    }

    [Fact]
    public async Task Updates_are_partial_and_null_clears_a_value()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid user = await CreateUserAsync(factory, "alice@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await PutAsync(admin, user, Values(("demo.department", "Sales"), ("demo.time-zone", "UTC"), ("demo.team-size", 3)));

        JsonElement afterPartial = await ValuesAsync(await PutAsync(admin, user, Values(("demo.time-zone", "Europe/Paris"))));
        afterPartial.GetProperty("demo.department").GetString().Should().Be("Sales", "keys that are not sent do not change");
        afterPartial.GetProperty("demo.time-zone").GetString().Should().Be("Europe/Paris");
        afterPartial.GetProperty("demo.team-size").GetDecimal().Should().Be(3);

        JsonElement afterClear = await ValuesAsync(await PutAsync(admin, user, Values(("demo.department", null), ("demo.team-size", null))));
        afterClear.TryGetProperty("demo.department", out _).Should().BeFalse();
        afterClear.TryGetProperty("demo.team-size", out _).Should().BeFalse();
        afterClear.GetProperty("demo.time-zone").GetString().Should().Be("Europe/Paris");

        // Clearing deletes the row; an optional blank text counts as empty.
        (await StoredKeysAsync(factory, user)).Should().BeEquivalentTo(["demo.time-zone"]);
        JsonElement afterBlank = await ValuesAsync(await PutAsync(admin, user, Values(("demo.time-zone", "  "))));
        afterBlank.EnumerateObject().Should().BeEmpty();
        (await StoredKeysAsync(factory, user)).Should().BeEmpty();
        (await PutAsync(admin, user, new { })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Permissions_and_R10_guard_the_admin_endpoints()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid target = await CreateUserAsync(factory, "target@example.test", [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        Guid superAdmin = await IdOfAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "reader@example.test", [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        await CreateUserAsync(factory, "writer-only@example.test", [AdminPermissions.AdminAccess, UsersModule.WritePermission]);
        await CreateUserAsync(factory, "manager@example.test", [AdminPermissions.AdminAccess, UsersModule.ReadPermission, UsersModule.WritePermission]);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        using HttpClient writerOnly = await SignInAsync(factory, "writer-only@example.test");
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        object body = Values(("demo.department", "Sales"));

        (await reader.GetAsync(Url($"/{target}/profile"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetAsync(Url("/profile-fields"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PutAsync(reader, target, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writerOnly.GetAsync(Url($"/{target}/profile"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writerOnly.GetAsync(Url("/profile-fields"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await PutAsync(manager, target, body)).StatusCode.Should().Be(HttpStatusCode.OK);

        // R10: a manager cannot change a user who holds more than they do (same rule and answer as the other user writes).
        HttpResponseMessage r10 = await PutAsync(manager, superAdmin, body);
        r10.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(r10)).Should().Be("You can only manage users whose permissions you all hold.");
        (await manager.GetAsync(Url($"/{superAdmin}/profile"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK, "reading is not restricted by R10");

        // Unknown user.
        (await PutAsync(manager, Guid.NewGuid(), body)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await manager.GetAsync(Url($"/{Guid.NewGuid()}/profile"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_self_endpoint_offers_and_accepts_only_user_editable_fields()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "plain@example.test", [AdminPermissions.AdminAccess]);
        using HttpClient plain = await SignInAsync(factory, "plain@example.test");
        using HttpClient administrator = await SignInAsync(factory, AdminEmail);
        await PutAsync(administrator, adminId, Values(("demo.department", "Finance")));

        using JsonDocument initial = JsonDocument.Parse(await plain.GetStringAsync(Url("/me/profile"), Ct));
        initial.RootElement.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString())
            .Should().Equal("demo.time-zone", "demo.team-size", "demo.badge", "demo.shift", "demo.birthday");
        initial.RootElement.GetProperty("values").EnumerateObject().Should().BeEmpty();
        JsonElement first = initial.RootElement.GetProperty("fields")[0];
        first.GetProperty("maxLength").GetInt32().Should().Be(64);
        first.GetProperty("editableBy").EnumerateArray().Select(e => e.GetString()).Should().Equal("admin", "user");

        HttpResponseMessage put = await plain.PutAsJsonAsync(
            Url("/me/profile"),
            Values(("demo.time-zone", "Asia/Tokyo"), ("demo.shift", "Night"), ("demo.birthday", "2000-01-02")),
            Ct);
        put.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument saved = JsonDocument.Parse(await put.Content.ReadAsStringAsync(Ct));
        saved.RootElement.GetProperty("fields").GetArrayLength().Should().Be(5);
        saved.RootElement.GetProperty("values").GetProperty("demo.time-zone").GetString().Should().Be("Asia/Tokyo");
        saved.RootElement.GetProperty("values").GetProperty("demo.shift").GetString().Should().Be("Night");

        // Admin-only fields (and unknown keys) are refused; validation applies.
        HttpResponseMessage refused = await plain.PutAsJsonAsync(
            Url("/me/profile"),
            Values(("demo.department", "Sales"), ("demo.start-date", "2024-01-01"), ("demo.nope", 1), ("demo.badge", "toolong")),
            Ct);
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        Dictionary<string, string[]> errors = await ErrorsAsync(refused);
        errors["demo.department"].Should().Equal("This field can't be changed here.");
        errors["demo.start-date"].Should().Equal("This field can't be changed here.");
        errors["demo.nope"].Should().Equal("Unknown field.");
        errors["demo.badge"].Should().Equal("Badge must be at most 5 characters.");

        // Admin-only values are not exposed on the self endpoint, and the admin-set value is untouched.
        using JsonDocument adminOwn = JsonDocument.Parse(await administrator.GetStringAsync(Url("/me/profile"), Ct));
        adminOwn.RootElement.GetProperty("values").EnumerateObject().Should().BeEmpty();
        (await ValuesAsync(await administrator.GetAsync(Url($"/{adminId}/profile"), Ct))).GetProperty("demo.department").GetString().Should().Be("Finance");

        using HttpClient anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await anonymous.GetAsync(Url("/me/profile"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Changes_are_audited_with_old_and_new_values()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid user = await CreateUserAsync(factory, "alice@example.test", [AdminPermissions.AdminAccess]);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient own = await SignInAsync(factory, "alice@example.test");

        await PutAsync(admin, user, Values(("demo.department", "Sales"), ("demo.start-date", "2024-05-06"), ("demo.team-size", 4)));
        await PutAsync(admin, user, Values(("demo.department", "Support"), ("demo.start-date", "2024-05-06"), ("demo.team-size", null)));
        await own.PutAsJsonAsync(Url("/me/profile"), Values(("demo.time-zone", "UTC")), Ct);
        await own.PutAsJsonAsync(Url("/me/profile"), Values(("demo.time-zone", "UTC")), Ct); // no change

        AuditEntryResponse[] updates = (await GetAuditAsync(admin, "users.profile.update")).OrderBy(e => e.Id).ToArray();
        updates.Should().HaveCount(2);
        updates[0].TargetType.Should().Be("user");
        updates[0].TargetId.Should().Be(user.ToString());
        updates[0].TargetLabel.Should().Be("alice@example.test");
        updates[0].ActorEmail.Should().Be(AdminEmail);
        Change(updates[0], "demo.department").Should().Be((null, "Sales"));
        Change(updates[0], "demo.start-date").Should().Be((null, "2024-05-06"));
        updates[0].Changes!.Value.EnumerateArray().Single(c => c.GetProperty("field").GetString() == "demo.team-size").GetProperty("new").GetDecimal().Should().Be(4);

        Change(updates[1], "demo.department").Should().Be(("Sales", "Support"));
        updates[1].Changes!.Value.EnumerateArray().Select(c => c.GetProperty("field").GetString())
            .Should().BeEquivalentTo(["demo.department", "demo.team-size"], "unchanged values are not recorded");
        updates[1].Changes!.Value.EnumerateArray().Single(c => c.GetProperty("field").GetString() == "demo.team-size").GetProperty("new").ValueKind.Should().Be(JsonValueKind.Null);

        AuditEntryResponse[] selfUpdates = (await GetAuditAsync(admin, "users.profile.self-update")).OrderBy(e => e.Id).ToArray();
        selfUpdates.Should().HaveCount(2);
        selfUpdates[0].ActorEmail.Should().Be("alice@example.test");
        selfUpdates[0].TargetId.Should().Be(user.ToString());
        Change(selfUpdates[0], "demo.time-zone").Should().Be((null, "UTC"));
        selfUpdates[1].Changes.Should().BeNull("saving the same value changes nothing");
    }

    [Fact]
    public async Task The_list_filters_by_field_value_for_every_type_and_returns_the_profile_of_list_fields()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test");
        Guid bob = await CreateUserAsync(factory, "bob@example.test");
        Guid carol = await CreateUserAsync(factory, "carol@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await PutAsync(admin, alice, Values(("demo.department", "Sales"), ("demo.team-size", 5), ("demo.remote", true), ("demo.badge", "Red_1"), ("demo.birthday", "1990-01-01"), ("demo.time-zone", "UTC")));
        await PutAsync(admin, bob, Values(("demo.department", "Support"), ("demo.team-size", 6), ("demo.remote", false), ("demo.badge", "blue"), ("demo.birthday", "1991-02-02")));
        await PutAsync(admin, carol, Values(("demo.department", "Sales")));

        async Task<string[]> Emails(string query) =>
            (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?" + query), Ct))!.Items.Select(i => i.Email).Order(StringComparer.Ordinal).ToArray();

        (await Emails("field=demo.department&fieldValue=Sales")).Should().Equal("alice@example.test", "carol@example.test");
        (await Emails("field=demo.department&fieldValue=sales")).Should().BeEmpty("a choice matches exactly");
        (await Emails("field=demo.team-size&fieldValue=6")).Should().Equal("bob@example.test");
        (await Emails("field=demo.team-size&fieldValue=6.0")).Should().Equal("bob@example.test");
        (await Emails("field=demo.remote&fieldValue=true")).Should().Equal("alice@example.test");
        (await Emails("field=demo.remote&fieldValue=false")).Should().Equal("bob@example.test");
        (await Emails("field=demo.birthday&fieldValue=1991-02-02")).Should().Equal("bob@example.test");
        (await Emails("field=demo.badge&fieldValue=RED")).Should().Equal(["alice@example.test"], "text matches case-insensitively and by containing");
        (await Emails("field=demo.badge&fieldValue=_")).Should().Equal(["alice@example.test"], "LIKE wildcards are escaped");
        (await Emails("field=demo.badge&fieldValue=%25")).Should().BeEmpty();
        (await Emails("field=demo.department&fieldValue=")).Should().HaveCount(4, "an empty value does not filter");
        (await Emails("field=demo.department&fieldValue=Sales&search=carol")).Should().Equal("carol@example.test");

        AdminPagedResult<UserResponse> page = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?sort=email&pageSize=10"), Ct))!;
        page.Items.Single(i => i.Id == alice).Profile!.Keys.Should().BeEquivalentTo(
            ["demo.department", "demo.team-size", "demo.remote", "demo.badge", "demo.birthday"], "only ShowInList fields are included");
        page.Items.Single(i => i.Id == carol).Profile!.Should().ContainSingle().Which.Key.Should().Be("demo.department");
        page.Items.Single(i => i.Id == bob).Profile!.Should().NotContainKey("demo.time-zone");
        using JsonDocument json = JsonDocument.Parse(await admin.GetStringAsync(Url("?search=alice"), Ct));
        JsonElement profile = json.RootElement.GetProperty("items")[0].GetProperty("profile");
        profile.GetProperty("demo.department").GetString().Should().Be("Sales");
        profile.GetProperty("demo.team-size").GetDecimal().Should().Be(5);
        profile.GetProperty("demo.remote").GetBoolean().Should().BeTrue();
        profile.GetProperty("demo.birthday").GetString().Should().Be("1990-01-01");

        foreach (string query in new[] { "field=demo.nope&fieldValue=x", "field=demo.time-zone&fieldValue=UTC", "field=demo.start-date&fieldValue=2024-01-01" })
        {
            HttpResponseMessage bad = await admin.GetAsync(Url("?" + query), Ct);
            bad.StatusCode.Should().Be(HttpStatusCode.BadRequest, query);
            (await ErrorsAsync(bad)).Should().ContainKey("field");
        }

        foreach (string query in new[] { "field=demo.team-size&fieldValue=abc", "field=demo.birthday&fieldValue=yesterday", "field=demo.remote&fieldValue=maybe" })
        {
            HttpResponseMessage bad = await admin.GetAsync(Url("?" + query), Ct);
            bad.StatusCode.Should().Be(HttpStatusCode.BadRequest, query);
            (await ErrorsAsync(bad)).Should().ContainKey("fieldValue");
        }
    }

    [Fact]
    public async Task Values_are_deleted_with_the_user_and_values_of_undeclared_keys_are_ignored()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid doomed = await CreateUserAsync(factory, "doomed@example.test");
        Guid kept = await CreateUserAsync(factory, "kept@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        foreach (Guid id in new[] { doomed, kept })
        {
            await PutAsync(admin, id, Values(("demo.department", "Sales"), ("demo.team-size", 2)));
        }

        // A row of a key no module declares any more.
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            ProfileDbContext db = scope.ServiceProvider.GetRequiredService<ProfileDbContext>();
            db.Values.Add(new ProfileValueRow { UserId = kept, Key = "demo.retired", TextValue = "old", UpdatedAt = DateTimeOffset.UtcNow, UpdatedById = kept });
            await db.SaveChangesAsync(Ct);
        }

        (await ValuesAsync(await admin.GetAsync(Url($"/{kept}/profile"), Ct))).TryGetProperty("demo.retired", out _).Should().BeFalse();
        (await PutAsync(admin, kept, Values(("demo.department", "Support")))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StoredKeysAsync(factory, kept)).Should().BeEquivalentTo(["demo.department", "demo.team-size", "demo.retired"], "undeclared rows are neither returned nor deleted");
        (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?search=kept"), Ct))!.Items.Single().Profile!.Should().NotContainKey("demo.retired");

        (await admin.DeleteAsync(Url($"/{doomed}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StoredKeysAsync(factory, doomed)).Should().BeEmpty();
        (await StoredKeysAsync(factory, kept)).Should().NotBeEmpty("other users' values stay");
    }

    [Fact]
    public async Task The_profile_schema_is_migrated_with_its_own_history()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        ProfileDbContext db = scope.ServiceProvider.GetRequiredService<ProfileDbContext>();

        (await db.Database.GetAppliedMigrationsAsync(Ct)).Should().ContainSingle().Which.Should().EndWith("_InitialProfile");
        scope.ServiceProvider.GetServices<IAdminModuleDatabase>().Should().Contain(d => d.Schema == "profile");
    }

    private static object Values(params (string Key, object? Value)[] values) =>
        new { values = values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal) };

    private static (string? Old, string? New) Change(AuditEntryResponse entry, string field)
    {
        JsonElement change = entry.Changes!.Value.EnumerateArray().Single(c => c.GetProperty("field").GetString() == field);
        return (change.GetProperty("old").GetString(), change.GetProperty("new").GetString());
    }

    private static async Task<AuditEntryResponse[]> GetAuditAsync(HttpClient client, string action) =>
        (await client.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(new Uri("/api/admin/audit?action=" + action, UriKind.Relative), Ct))!.Items.ToArray();

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid userId, object body) =>
        client.PutAsJsonAsync(Url($"/{userId}/profile"), body, Ct);

    private static async Task<JsonElement> ValuesAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("values").Clone();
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

    private static async Task<string[]> StoredKeysAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        ProfileDbContext db = scope.ServiceProvider.GetRequiredService<ProfileDbContext>();
        return await db.Values.AsNoTracking().Where(v => v.UserId == userId).Select(v => v.Key).ToArrayAsync(Ct);
    }

    private async Task<DemoHostFactory> CreateHostAsync() =>
        new(
            await postgres.CreateDatabaseAsync(),
            new Dictionary<string, string?>
            {
                ["Admin:Bootstrap:Email"] = AdminEmail,
                ["Admin:Bootstrap:Password"] = Password,
                ["Admin:Bootstrap:DisplayName"] = "Test Admin",
            },
            configureServices: AddTestFields);

    /// <summary>Adds the extra fields to the manifest (their declarations are covered by the unit tests).</summary>
    private static void AddTestFields(IServiceCollection services)
    {
        var original = (AdminManifest)services.Single(s => s.ServiceType == typeof(AdminManifest)).ImplementationInstance!;
        List<AdminProfileFieldInfo> fields = original.ProfileFields.Concat(ExtraFields.Select(f => new AdminProfileFieldInfo(DemoModuleId, f))).ToList();
        var manifest = new AdminManifest(original.ModuleInstances, original.Modules, original.Navigation, original.Permissions, original.Settings, original.EmailTemplates, fields, original.Pages);

        services.RemoveAll<AdminManifest>();
        services.RemoveAll<IAdminManifest>();
        services.AddSingleton(manifest);
        services.AddSingleton<IAdminManifest>(manifest);
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<Guid> CreateUserAsync(WebApplicationFactory<Program> factory, string email, string[]? permissions = null)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = email.Split('@')[0], CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        if (permissions is { Length: > 0 })
        {
            var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            foreach (string permission in permissions)
            {
                await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
            }

            await users.AddToRoleAsync(user, role.Name!);
        }

        return user.Id;
    }

    private static async Task<Guid> IdOfAsync(WebApplicationFactory<Program> factory, string email)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        return (await users.FindByEmailAsync(email))!.Id;
    }
}
