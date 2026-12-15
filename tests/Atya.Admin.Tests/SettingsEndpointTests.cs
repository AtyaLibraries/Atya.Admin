using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Settings;
using Atya.Admin.SystemInfo;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class SettingsEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private const string Special = "settings.special";
    private const string PageSizeKey = UsersModule.DefaultPageSizeSetting;
    private const string ShowEnvironmentKey = SystemInfoModule.ShowEnvironmentSetting;

    private const string TitleKey = "settings.test.title";
    private const string NotesKey = "settings.test.notes";
    private const string ModeKey = "settings.test.mode";
    private const string FlagKey = "settings.test.flag";
    private const string RestrictedKey = "settings.test.restricted";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static readonly SettingDefinition[] TestSettings =
    [
        new(TitleKey, "Title", SettingType.String, "Hello", Group: "B group", MaxLength: 10),
        new(NotesKey, "Notes", SettingType.Text, null, Group: "A group", Required: false),
        new(ModeKey, "Mode", SettingType.Choice, "fast", Group: "A group", Options: ["fast", "slow"]),
        new(FlagKey, "Flag", SettingType.Boolean, false, Group: "A group"),
        new(RestrictedKey, "Restricted", SettingType.String, "x", Group: "B group", Permission: Special),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path = "") => new("/api/admin/settings" + path, UriKind.Relative);

    [Fact]
    public async Task Startup_creates_the_settings_schema_with_its_tables_and_history()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        factory.CreateClient().Dispose();

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = 'settings' ORDER BY table_name", connection);
        var tables = new List<string>();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tables.Add(reader.GetString(0));
            }
        }

        tables.Should().Equal("__ef_migrations_history", "setting_changes", "setting_values");

        await using var types = new NpgsqlCommand(
            "SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = 'settings' AND column_name IN ('value', 'old_value', 'new_value')",
            connection);
        var columns = new List<(string Name, string Type)>();
        await using (NpgsqlDataReader typeReader = await types.ExecuteReaderAsync(Ct))
        {
            while (await typeReader.ReadAsync(Ct))
            {
                columns.Add((typeReader.GetString(0), typeReader.GetString(1)));
            }
        }

        columns.Should().HaveCount(3).And.OnlyContain(c => c.Type == "jsonb");
    }

    [Fact]
    public async Task List_returns_every_declared_setting_with_defaults_ordered_by_module_group_and_name()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        SettingDto[] list = (await admin.GetFromJsonAsync<SettingDto[]>(Url(), Ct))!;

        list.Select(s => s.Key).Should().Equal(
            ShowEnvironmentKey,
            PageSizeKey,
            UsersModule.UnusedDaysSetting,
            FlagKey,
            ModeKey,
            NotesKey,
            RestrictedKey,
            TitleKey,
            AuditModule.RetentionDaysSetting,
            EmailModule.ProductNameSetting,
            EmailModule.DeliveryEnabledSetting,
            EmailModule.RetentionDaysSetting,
            EmailModule.NewSignInAlertSetting,
            EmailModule.PasskeyAlertSetting,
            EmailModule.SenderAddressSetting,
            EmailModule.SenderNameSetting);

        SettingDto pageSize = list.Single(s => s.Key == PageSizeKey);
        pageSize.ModuleId.Should().Be("users");
        pageSize.ModuleName.Should().Be("Users");
        pageSize.Group.Should().Be("List");
        pageSize.DisplayName.Should().Be("Default page size");
        pageSize.Description.Should().NotBeNullOrEmpty();
        pageSize.Type.Should().Be("integer");
        pageSize.Required.Should().BeTrue();
        pageSize.Min.Should().Be(5);
        pageSize.Max.Should().Be(100);
        pageSize.MaxLength.Should().BeNull();
        pageSize.Options.Should().BeNull();
        pageSize.DefaultValue.GetInt64().Should().Be(20);
        pageSize.Value.GetInt64().Should().Be(20);
        pageSize.IsDefault.Should().BeTrue();
        pageSize.Version.Should().Be(0);
        pageSize.UpdatedAt.Should().BeNull();
        pageSize.UpdatedBy.Should().BeNull();
        pageSize.CanEdit.Should().BeTrue();

        SettingDto environment = list.Single(s => s.Key == ShowEnvironmentKey);
        environment.Type.Should().Be("boolean");
        environment.ModuleName.Should().Be("System");
        environment.Value.GetBoolean().Should().BeTrue();

        SettingDto title = list.Single(s => s.Key == TitleKey);
        title.Type.Should().Be("string");
        title.MaxLength.Should().Be(10);

        SettingDto notes = list.Single(s => s.Key == NotesKey);
        notes.Type.Should().Be("text");
        notes.MaxLength.Should().Be(2000);
        notes.Required.Should().BeFalse();
        notes.Value.ValueKind.Should().Be(JsonValueKind.Null);

        SettingDto mode = list.Single(s => s.Key == ModeKey);
        mode.Type.Should().Be("choice");
        mode.Options.Should().Equal("fast", "slow");

        SettingDto one = (await admin.GetFromJsonAsync<SettingDto>(Url("/" + PageSizeKey), Ct))!;
        one.Key.Should().Be(PageSizeKey);
        one.Version.Should().Be(0);
    }

    [Fact]
    public async Task Unknown_keys_return_404_on_every_endpoint()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await admin.GetAsync(Url("/users.nope.x"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PutAsync(admin, "users.nope.x", 1, 0)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync(Url("/users.nope.x/reset"), new { version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(Url("/users.nope.x/history"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Saving_an_integer_stores_it_and_records_who_changed_it()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await PutAsync(admin, PageSizeKey, 30, 0);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        SettingDto saved = (await response.Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        saved.Value.GetInt64().Should().Be(30);
        saved.DefaultValue.GetInt64().Should().Be(20);
        saved.IsDefault.Should().BeFalse();
        saved.Version.Should().Be(1);
        saved.UpdatedBy.Should().Be(AdminEmail);
        saved.UpdatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        SettingDto read = (await admin.GetFromJsonAsync<SettingDto>(Url("/" + PageSizeKey), Ct))!;
        read.Value.GetInt64().Should().Be(30);
        read.Version.Should().Be(1);

        SettingDto second = (await (await PutAsync(admin, PageSizeKey, 40, 1)).Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        second.Version.Should().Be(2);
    }

    [Fact]
    public async Task Integer_values_are_validated()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (object? Value, string Message)[] cases =
        [
            ("abc", "Must be a whole number."),
            ("30", "Must be a whole number."),
            (4.5, "Must be a whole number."),
            (true, "Must be a whole number."),
            (4, "Must be at least 5."),
            (-1, "Must be at least 5."),
            (101, "Must be at most 100."),
            (null, "Enter a value."),
        ];

        foreach ((object? value, string message) in cases)
        {
            HttpResponseMessage response = await PutAsync(admin, PageSizeKey, value, 0);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"value {value ?? "null"}");
            (await ErrorsAsync(response, "value")).Should().Equal(message);
        }

        (await PutAsync(admin, PageSizeKey, 5, 0)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PutAsync(admin, PageSizeKey, 100, 1)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<SettingDto>(Url("/" + PageSizeKey), Ct))!.Version.Should().Be(2);
    }

    [Fact]
    public async Task Required_strings_are_trimmed_and_limited_in_length()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        foreach (object? empty in new object?[] { null, string.Empty, "   " })
        {
            HttpResponseMessage response = await PutAsync(admin, TitleKey, empty, 0);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ErrorsAsync(response, "value")).Should().Equal("Enter a value.");
        }

        HttpResponseMessage tooLong = await PutAsync(admin, TitleKey, new string('a', 11), 0);
        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(tooLong, "value")).Should().Equal("Must be at most 10 characters.");

        (await PutAsync(admin, TitleKey, 5, 0)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Trimming comes first: ten characters plus padding fits.
        SettingDto saved = (await (await PutAsync(admin, TitleKey, "  abcdefghij  ", 0)).Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        saved.Value.GetString().Should().Be("abcdefghij");
        saved.Version.Should().Be(1);
    }

    [Fact]
    public async Task Optional_text_stores_null_when_emptied()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        SettingDto filled = (await (await PutAsync(admin, NotesKey, "  first line\nsecond line  ", 0)).Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        filled.Value.GetString().Should().Be("first line\nsecond line");
        filled.Version.Should().Be(1);

        SettingDto emptied = (await (await PutAsync(admin, NotesKey, "   ", 1)).Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        emptied.Value.ValueKind.Should().Be(JsonValueKind.Null);
        emptied.IsDefault.Should().BeFalse();
        emptied.Version.Should().Be(2);

        HttpResponseMessage tooLong = await PutAsync(admin, NotesKey, new string('a', 2001), 2);
        (await ErrorsAsync(tooLong, "value")).Should().Equal("Must be at most 2000 characters.");
    }

    [Fact]
    public async Task Booleans_and_choices_are_validated()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        foreach (object? bad in new object?[] { "true", 1, "yes" })
        {
            HttpResponseMessage response = await PutAsync(admin, FlagKey, bad, 0);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ErrorsAsync(response, "value")).Should().Equal("Must be true or false.");
        }

        (await ErrorsAsync(await PutAsync(admin, FlagKey, null, 0), "value")).Should().Equal("Enter a value.");
        (await (await PutAsync(admin, FlagKey, true, 0)).Content.ReadFromJsonAsync<SettingDto>(Ct))!.Value.GetBoolean().Should().BeTrue();

        foreach (object? bad in new object?[] { "medium", "FAST", 3 })
        {
            HttpResponseMessage response = await PutAsync(admin, ModeKey, bad, 0);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ErrorsAsync(response, "value")).Should().Equal("Choose one of: fast, slow.");
        }

        (await ErrorsAsync(await PutAsync(admin, ModeKey, string.Empty, 0), "value")).Should().Equal("Enter a value.");
        SettingDto slow = (await (await PutAsync(admin, ModeKey, " slow ", 0)).Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        slow.Value.GetString().Should().Be("slow");
    }

    [Fact]
    public async Task A_stale_version_returns_409_on_save_and_reset()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await PutAsync(admin, PageSizeKey, 30, 0)).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage stale = await PutAsync(admin, PageSizeKey, 40, 0);
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DetailAsync(stale)).Should().Be("Someone else changed this setting. Reload and try again.");

        (await PutAsync(admin, PageSizeKey, 40, 7)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        HttpResponseMessage staleReset = await admin.PostAsJsonAsync(Url($"/{PageSizeKey}/reset"), new { version = 0 }, Ct);
        staleReset.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DetailAsync(staleReset)).Should().Be("Someone else changed this setting. Reload and try again.");

        (await admin.GetFromJsonAsync<SettingDto>(Url("/" + PageSizeKey), Ct))!.Value.GetInt64().Should().Be(30);
        (await GetHistoryAsync(admin, PageSizeKey)).TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task Saving_the_current_value_changes_nothing()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        // Equal to the default while nothing is stored: stays a default.
        SettingDto sameAsDefault = (await (await PutAsync(admin, PageSizeKey, 20, 0)).Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        sameAsDefault.IsDefault.Should().BeTrue();
        sameAsDefault.Version.Should().Be(0);
        (await GetHistoryAsync(admin, PageSizeKey)).TotalCount.Should().Be(0);

        (await PutAsync(admin, PageSizeKey, 30, 0)).StatusCode.Should().Be(HttpStatusCode.OK);
        SettingDto again = (await (await PutAsync(admin, PageSizeKey, 30, 1)).Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        again.Version.Should().Be(1);
        again.UpdatedBy.Should().Be(AdminEmail);
        (await GetHistoryAsync(admin, PageSizeKey)).TotalCount.Should().Be(1);

        // Text that trims to the stored value is the same value.
        (await PutAsync(admin, TitleKey, "Same", 0)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await PutAsync(admin, TitleKey, "  Same ", 1)).Content.ReadFromJsonAsync<SettingDto>(Ct))!.Version.Should().Be(1);
        (await GetHistoryAsync(admin, TitleKey)).TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task Reset_returns_to_the_default_and_is_recorded()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await PutAsync(admin, PageSizeKey, 30, 0)).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage reset = await admin.PostAsJsonAsync(Url($"/{PageSizeKey}/reset"), new { version = 1 }, Ct);

        reset.StatusCode.Should().Be(HttpStatusCode.OK);
        SettingDto after = (await reset.Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        after.IsDefault.Should().BeTrue();
        after.Version.Should().Be(0);
        after.Value.GetInt64().Should().Be(20);
        after.UpdatedAt.Should().BeNull();
        after.UpdatedBy.Should().BeNull();

        SettingHistoryDto history = await GetHistoryAsync(admin, PageSizeKey);
        history.Items.Should().HaveCount(2);
        history.Items[0].OldValue.GetInt64().Should().Be(30);
        history.Items[0].NewValue.ValueKind.Should().Be(JsonValueKind.Null);
        history.Items[1].OldValue.ValueKind.Should().Be(JsonValueKind.Null);
        history.Items[1].NewValue.GetInt64().Should().Be(30);

        // Resetting a default is a no-op.
        HttpResponseMessage again = await admin.PostAsJsonAsync(Url($"/{PageSizeKey}/reset"), new { version = 0 }, Ct);
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetHistoryAsync(admin, PageSizeKey)).TotalCount.Should().Be(2);

        // Saving after a reset starts again at version 1.
        (await (await PutAsync(admin, PageSizeKey, 50, 0)).Content.ReadFromJsonAsync<SettingDto>(Ct))!.Version.Should().Be(1);
    }

    [Fact]
    public async Task History_is_newest_first_paged_and_names_who_changed_what()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        int version = 0;
        foreach (int value in new[] { 10, 20, 30, 40, 50 })
        {
            (await PutAsync(admin, PageSizeKey, value, version++)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        SettingHistoryDto first = await GetHistoryAsync(admin, PageSizeKey, "?pageSize=2");
        first.PageNumber.Should().Be(1);
        first.PageSize.Should().Be(2);
        first.TotalCount.Should().Be(5);
        first.TotalPages.Should().Be(3);
        first.Items.Select(i => i.NewValue.GetInt64()).Should().Equal(50, 40);
        first.Items.Select(i => i.OldValue.GetInt64()).Should().Equal(40, 30);
        first.Items.Should().OnlyContain(i => i.ChangedBy == AdminEmail);
        first.Items.Select(i => i.ChangedAt).Should().BeInDescendingOrder();

        SettingHistoryDto last = await GetHistoryAsync(admin, PageSizeKey, "?page=3&pageSize=2");
        last.Items.Should().ContainSingle().Which.NewValue.GetInt64().Should().Be(10);
        last.Items[0].OldValue.ValueKind.Should().Be(JsonValueKind.Null);

        SettingHistoryDto beyond = await GetHistoryAsync(admin, PageSizeKey, "?page=9&pageSize=2");
        beyond.Items.Should().BeEmpty();
        beyond.TotalCount.Should().Be(5);

        SettingHistoryDto defaults = await GetHistoryAsync(admin, PageSizeKey);
        defaults.PageSize.Should().Be(20);
        defaults.Items.Should().HaveCount(5);

        SettingHistoryDto empty = await GetHistoryAsync(admin, ShowEnvironmentKey);
        empty.Items.Should().BeEmpty();
        empty.TotalCount.Should().Be(0);
        empty.TotalPages.Should().Be(0);

        (await admin.GetAsync(Url($"/{PageSizeKey}/history?pageSize=101"), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.GetAsync(Url($"/{PageSizeKey}/history?pageSize=0"), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.GetAsync(Url($"/{PageSizeKey}/history?page=0"), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetHistoryAsync(admin, PageSizeKey, "?pageSize=100")).PageSize.Should().Be(100);
    }

    [Fact]
    public async Task A_setting_with_an_extra_permission_needs_it_to_change_and_reset()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "writer@example.test", AdminPermissions.AdminAccess, SettingsModule.ReadPermission, SettingsModule.WritePermission);
        await CreateUserAsync(factory, "special@example.test", AdminPermissions.AdminAccess, SettingsModule.ReadPermission, SettingsModule.WritePermission, Special);
        using HttpClient writer = await SignInAsync(factory, "writer@example.test");
        using HttpClient special = await SignInAsync(factory, "special@example.test");

        (await PutAsync(writer, RestrictedKey, "y", 0)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writer.PostAsJsonAsync(Url($"/{RestrictedKey}/reset"), new { version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.GetFromJsonAsync<SettingDto>(Url("/" + RestrictedKey), Ct))!.IsDefault.Should().BeTrue();

        // An unknown key stays a 404, and ordinary settings stay editable.
        (await PutAsync(writer, "settings.test.unknown", "y", 0)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PutAsync(writer, TitleKey, "ok", 0)).StatusCode.Should().Be(HttpStatusCode.OK);

        SettingDto[] writerView = (await writer.GetFromJsonAsync<SettingDto[]>(Url(), Ct))!;
        writerView.Single(s => s.Key == RestrictedKey).CanEdit.Should().BeFalse();
        writerView.Single(s => s.Key == RestrictedKey).Value.GetString().Should().Be("x", "reading is allowed");
        writerView.Where(s => s.Key != RestrictedKey).Should().OnlyContain(s => s.CanEdit);
        (await writer.GetFromJsonAsync<SettingDto>(Url("/" + RestrictedKey), Ct))!.CanEdit.Should().BeFalse();

        HttpResponseMessage allowed = await PutAsync(special, RestrictedKey, "y", 0);
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
        SettingDto saved = (await allowed.Content.ReadFromJsonAsync<SettingDto>(Ct))!;
        saved.CanEdit.Should().BeTrue();
        saved.UpdatedBy.Should().Be("special@example.test");
        (await special.PostAsJsonAsync(Url($"/{RestrictedKey}/reset"), new { version = 1 }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await writer.GetFromJsonAsync<SettingDto>(Url("/" + RestrictedKey), Ct))!.CanEdit.Should().BeFalse();

        // Super-admins hold every declared permission, including the extra one.
        (await admin.GetFromJsonAsync<SettingDto[]>(Url(), Ct))!.Should().OnlyContain(s => s.CanEdit);
    }

    [Fact]
    public async Task Readers_see_settings_but_cannot_change_them()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "reader@example.test", AdminPermissions.AdminAccess, SettingsModule.ReadPermission);
        await CreateUserAsync(factory, "nobody@example.test", AdminPermissions.AdminAccess);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        using HttpClient nobody = await SignInAsync(factory, "nobody@example.test");

        (await reader.GetFromJsonAsync<SettingDto[]>(Url(), Ct))!.Should().OnlyContain(s => !s.CanEdit);
        (await reader.GetAsync(Url($"/{PageSizeKey}/history"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PutAsync(reader, PageSizeKey, 30, 0)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PostAsJsonAsync(Url($"/{PageSizeKey}/reset"), new { version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await nobody.GetAsync(Url(), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await nobody.GetAsync(Url("/" + PageSizeKey), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await nobody.GetAsync(Url($"/{PageSizeKey}/history"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        AdminManifestResponse manifest = (await reader.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct))!;
        manifest.Navigation.Should().Contain(n => n.Id == "settings.list" && n.Route == "/settings");
        manifest.Permissions.Should().Contain(p => p.Name == SettingsModule.WritePermission && p.IsDangerous);
    }

    [Fact]
    public async Task Stored_values_of_settings_that_are_no_longer_declared_are_ignored()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(Ct);
            await using var insert = new NpgsqlCommand(
                "INSERT INTO settings.setting_values (key, value, version, updated_at, updated_by_id, updated_by_email) VALUES ('old.module.gone', '\"x\"', 1, now(), gen_random_uuid(), 'a@b.c')",
                connection);
            await insert.ExecuteNonQueryAsync(Ct);
        }

        SettingDto[] list = (await admin.GetFromJsonAsync<SettingDto[]>(Url(), Ct))!;

        list.Should().NotContain(s => s.Key == "old.module.gone");
        (await admin.GetAsync(Url("/old.module.gone"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_user_list_uses_the_default_page_size_setting_when_no_page_size_is_given()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        for (int i = 0; i < 6; i++)
        {
            await CreateUserAsync(factory, $"user{i}@example.test");
        }

        AdminPagedResult<UserResponse> before = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(new Uri("/api/admin/users", UriKind.Relative), Ct))!;
        before.PageSize.Should().Be(20);
        before.TotalCount.Should().Be(7);

        (await PutAsync(admin, PageSizeKey, 5, 0)).StatusCode.Should().Be(HttpStatusCode.OK);

        AdminPagedResult<UserResponse> after = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(new Uri("/api/admin/users", UriKind.Relative), Ct))!;
        after.PageSize.Should().Be(5);
        after.Items.Should().HaveCount(5);
        after.TotalPages.Should().Be(2);

        // An explicit page size still wins.
        AdminPagedResult<UserResponse> explicitSize = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(new Uri("/api/admin/users?pageSize=3", UriKind.Relative), Ct))!;
        explicitSize.PageSize.Should().Be(3);

        // Every module reads the new value at once: the cache is dropped on write.
        IAdminSettings settings = factory.Services.GetRequiredService<IAdminSettings>();
        (await settings.GetAsync<long>(PageSizeKey, Ct)).Should().Be(5);
        (await settings.GetAsync<int>(PageSizeKey, Ct)).Should().Be(5);

        (await admin.PostAsJsonAsync(Url($"/{PageSizeKey}/reset"), new { version = 1 }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await settings.GetAsync<long>(PageSizeKey, Ct)).Should().Be(20);
        (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(new Uri("/api/admin/users", UriKind.Relative), Ct))!.PageSize.Should().Be(20);

        Func<Task> unknown = async () => await settings.GetAsync<long>("users.nope.x", Ct);
        await unknown.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task The_system_page_hides_the_environment_when_the_setting_is_off()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Uri info = new("/api/admin/system/info", UriKind.Relative);

        (await admin.GetFromJsonAsync<SystemInfoResponse>(info, Ct))!.Environment.Should().Be("Development");

        (await PutAsync(admin, ShowEnvironmentKey, false, 0)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<SystemInfoResponse>(info, Ct))!.Environment.Should().BeNull();

        (await PutAsync(admin, ShowEnvironmentKey, true, 1)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<SystemInfoResponse>(info, Ct))!.Environment.Should().Be("Development");
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string key, object? value, int version) =>
        client.PutAsJsonAsync(Url("/" + key), new { value, version }, Ct);

    private static async Task<SettingHistoryDto> GetHistoryAsync(HttpClient client, string key, string query = "") =>
        (await client.GetFromJsonAsync<SettingHistoryDto>(Url($"/{key}/history{query}"), Ct))!;

    private static async Task<string> DetailAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("detail").GetString()!;
    }

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();
    }

    /// <summary>Adds the test settings and the extra permission to the manifest (their declarations are covered by the unit tests).</summary>
    private static void AddTestSettings(IServiceCollection services)
    {
        var original = (AdminManifest)services.Single(s => s.ServiceType == typeof(AdminManifest)).ImplementationInstance!;
        List<PermissionDefinition> permissions = original.Permissions
            .Append(new PermissionDefinition(Special, "Change restricted settings"))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
        List<AdminSettingInfo> settings = original.Settings.Concat(TestSettings.Select(s => new AdminSettingInfo(SettingsModule.Id, s))).ToList();
        var manifest = new AdminManifest(original.ModuleInstances, original.Modules, original.Navigation, permissions, settings, original.EmailTemplates, original.ProfileFields, original.Pages);

        services.RemoveAll<AdminManifest>();
        services.RemoveAll<IAdminManifest>();
        services.AddSingleton(manifest);
        services.AddSingleton<IAdminManifest>(manifest);
    }

    private static DemoHostFactory CreateHost(string connectionString) =>
        new(
            connectionString,
            new Dictionary<string, string?>
            {
                ["Admin:Bootstrap:Email"] = AdminEmail,
                ["Admin:Bootstrap:Password"] = Password,
                ["Admin:Bootstrap:DisplayName"] = "Test Admin",
            },
            configureServices: AddTestSettings);

    private async Task<DemoHostFactory> CreateHostAsync() => CreateHost(await postgres.CreateDatabaseAsync());

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Creates a user; with permissions, also a role that holds exactly those (no role otherwise).</summary>
    private static async Task CreateUserAsync(WebApplicationFactory<Program> factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = email, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        if (permissions.Length > 0)
        {
            var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            foreach (string permission in permissions)
            {
                (await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission))).Succeeded.Should().BeTrue();
            }

            (await users.AddToRoleAsync(user, role.Name!)).Succeeded.Should().BeTrue();
        }
    }

    private sealed record SettingDto(
        string Key,
        string ModuleId,
        string ModuleName,
        string Group,
        string DisplayName,
        string? Description,
        string Type,
        bool Required,
        int? MaxLength,
        long? Min,
        long? Max,
        string[]? Options,
        JsonElement DefaultValue,
        JsonElement Value,
        bool IsDefault,
        int Version,
        DateTimeOffset? UpdatedAt,
        string? UpdatedBy,
        bool CanEdit);

    private sealed record SettingChangeDto(DateTimeOffset ChangedAt, string ChangedBy, JsonElement OldValue, JsonElement NewValue);

    private sealed record SettingHistoryDto(SettingChangeDto[] Items, int PageNumber, int PageSize, int TotalCount, int TotalPages);
}
