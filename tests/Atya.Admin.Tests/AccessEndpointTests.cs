using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Access;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class AccessEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private const string Access = AdminPermissions.AdminAccess;
    private const string RolesRead = AccessModule.RolesReadPermission;
    private const string RolesWrite = AccessModule.RolesWritePermission;
    private const string RolesAssign = AccessModule.RolesAssignPermission;
    private const string UsersRead = UsersModule.ReadPermission;
    private const string UsersWrite = UsersModule.WritePermission;

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path = "") => new("/api/admin/access" + path, UriKind.Relative);

    [Fact]
    public async Task Roles_round_trip_create_list_edit_assign_and_delete()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid userId = await CreateUserAsync(factory, "alice@example.test");

        HttpResponseMessage created = await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("  Support Team  ", [UsersWrite, UsersRead]), Ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        RoleResponse role = (await created.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        created.Headers.Location!.ToString().Should().EndWith($"/api/admin/access/roles/{role.Id}");
        role.Name.Should().Be("Support Team");
        role.IsBuiltIn.Should().BeFalse();
        role.Permissions.Should().Equal(UsersRead, UsersWrite);
        role.UnknownPermissions.Should().BeEmpty();
        role.UserCount.Should().Be(0);
        role.ConcurrencyStamp.Should().NotBeNullOrEmpty();

        RoleResponse[] list = (await admin.GetFromJsonAsync<RoleResponse[]>(Url("/roles"), Ct))!;
        list[0].Name.Should().Be(AdminPermissions.SuperAdminRole);
        list[0].IsBuiltIn.Should().BeTrue();
        list[0].Permissions.Should().BeEquivalentTo(DeclaredPermissions(factory));
        list[0].Permissions.Should().BeInAscendingOrder(StringComparer.Ordinal);
        list.Select(r => r.Name).Skip(1).Should().Contain("Support Team");

        (await admin.GetFromJsonAsync<RoleResponse>(Url($"/roles/{role.Id}"), Ct))!.Name.Should().Be("Support Team");

        HttpResponseMessage assigned = await admin.PutAsJsonAsync(Url($"/users/{userId}/roles"), new SetUserRolesRequest([role.Id]), Ct);
        assigned.StatusCode.Should().Be(HttpStatusCode.OK);
        (await assigned.Content.ReadFromJsonAsync<RoleRef[]>(Ct))!.Should().ContainSingle().Which.Should().BeEquivalentTo(new RoleRef(role.Id, "Support Team", false));
        (await admin.GetFromJsonAsync<RoleResponse>(Url($"/roles/{role.Id}"), Ct))!.UserCount.Should().Be(1);

        HttpResponseMessage updated = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Support", [UsersRead], role.ConcurrencyStamp), Ct);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        RoleResponse after = (await updated.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        after.Name.Should().Be("Support");
        after.Permissions.Should().Equal(UsersRead);
        after.ConcurrencyStamp.Should().NotBe(role.ConcurrencyStamp);
        after.UserCount.Should().Be(1);

        (await admin.DeleteAsync(Url($"/roles/{role.Id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.GetAsync(Url($"/roles/{role.Id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetFromJsonAsync<RoleRef[]>(Url($"/users/{userId}/roles"), Ct))!.Should().BeEmpty("deleting a role removes it from its users");
    }

    [Fact]
    public async Task R9_role_names_are_validated_and_unique_ignoring_case()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Editors", []), Ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        (string? Name, string Message)[] cases =
        [
            (null, "Enter a role name."),
            ("   ", "Enter a role name."),
            (new string('a', 65), "Role name must be at most 64 characters."),
            ("bad/name", "Use only letters, digits, spaces, - and _."),
            ("<script>", "Use only letters, digits, spaces, - and _."),
            ("editors", "A role with this name already exists."),
            (" EDITORS ", "A role with this name already exists."),
            ("Super-Admin", "A role with this name already exists."),
            ("super-admin", "A role with this name already exists."),
        ];

        foreach ((string? name, string message) in cases)
        {
            HttpResponseMessage response = await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest(name, []), Ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"name '{name}'");
            (await ErrorsAsync(response, "name")).Should().Equal(message);
        }

        (await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest(new string('a', 64), []), Ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Ünï-co_de 2", []), Ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        // Renaming checks the same rules, but a role may keep (or re-case) its own name.
        RoleResponse editors = (await admin.GetFromJsonAsync<RoleResponse[]>(Url("/roles"), Ct))!.Single(r => r.Name == "Editors");
        HttpResponseMessage recase = await admin.PutAsJsonAsync(Url($"/roles/{editors.Id}"), new UpdateRoleRequest("EDITORS", [], editors.ConcurrencyStamp), Ct);
        recase.StatusCode.Should().Be(HttpStatusCode.OK);
        string stamp = (await recase.Content.ReadFromJsonAsync<RoleResponse>(Ct))!.ConcurrencyStamp;
        HttpResponseMessage clash = await admin.PutAsJsonAsync(Url($"/roles/{editors.Id}"), new UpdateRoleRequest("super-admin", [], stamp), Ct);
        clash.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(clash, "name")).Should().Equal("A role with this name already exists.");
    }

    [Fact]
    public async Task R8_unknown_permissions_are_rejected_on_create_and_update()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage create = await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Ghosts", [UsersRead, "ghost.read", "ghost.write"]), Ct);
        create.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(create, "permissions")).Should().BeEquivalentTo("Unknown permission: ghost.read.", "Unknown permission: ghost.write.");

        RoleResponse role = await CreateRoleAsync(admin, "Real", UsersRead);
        HttpResponseMessage update = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Real", ["ghost.read"], role.ConcurrencyStamp), Ct);
        update.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(update, "permissions")).Should().Equal("Unknown permission: ghost.read.");
    }

    [Fact]
    public async Task R1_a_role_manager_cannot_grant_or_remove_permissions_they_do_not_hold()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "manager@example.test", Access, RolesRead, RolesWrite, UsersRead);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");

        // Create with permissions they lack (names sorted).
        HttpResponseMessage create = await manager.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Sneaky", [UsersWrite, UsersRead, UsersModule.AdvancedPermission]), Ct);
        create.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(create)).Should().Be("You can only grant or remove permissions you hold: users.advanced, users.write.");

        // Escalation attempt: add users.write to a role they may edit.
        RoleResponse small = await CreateRoleAsync(manager, "Small", UsersRead);
        HttpResponseMessage escalate = await manager.PutAsJsonAsync(Url($"/roles/{small.Id}"), new UpdateRoleRequest("Small", [UsersRead, UsersWrite], small.ConcurrencyStamp), Ct);
        escalate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(escalate)).Should().Be("You can only grant or remove permissions you hold: users.write.");
        (await GetRoleAsync(admin, small.Id)).Permissions.Should().Equal(UsersRead);

        // Removing a permission they lack is refused too, while keeping it in the set is not a change.
        RoleResponse mixed = await CreateRoleAsync(admin, "Mixed", UsersRead, UsersWrite);
        HttpResponseMessage remove = await manager.PutAsJsonAsync(Url($"/roles/{mixed.Id}"), new UpdateRoleRequest("Mixed", [UsersRead], mixed.ConcurrencyStamp), Ct);
        remove.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(remove)).Should().Be("You can only grant or remove permissions you hold: users.write.");

        // Allowed: changing a permission they hold on a role they hold in full.
        HttpResponseMessage fine = await manager.PutAsJsonAsync(Url($"/roles/{small.Id}"), new UpdateRoleRequest("Small", [], small.ConcurrencyStamp), Ct);
        fine.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Stale_permission_claims_are_listed_and_dropped_on_save_without_a_hold_check()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "manager@example.test", Access, RolesRead, RolesWrite, UsersRead);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        (Guid roleId, _) = await SeedRoleAsync(factory, "Legacy", UsersRead, "legacy.thing.read");

        RoleResponse before = await GetRoleAsync(admin, roleId);
        before.Permissions.Should().Equal(UsersRead);
        before.UnknownPermissions.Should().Equal("legacy.thing.read");

        HttpResponseMessage saved = await manager.PutAsJsonAsync(Url($"/roles/{roleId}"), new UpdateRoleRequest("Legacy", [UsersRead], before.ConcurrencyStamp), Ct);

        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        RoleResponse after = (await saved.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        after.UnknownPermissions.Should().BeEmpty();
        after.Permissions.Should().Equal(UsersRead);
    }

    [Fact]
    public async Task R2_renaming_or_deleting_needs_every_permission_of_the_role()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "manager@example.test", Access, RolesRead, RolesWrite, UsersRead);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        RoleResponse big = await CreateRoleAsync(admin, "Big", UsersRead, UsersWrite);
        RoleResponse small = await CreateRoleAsync(admin, "Small", UsersRead);

        HttpResponseMessage rename = await manager.PutAsJsonAsync(Url($"/roles/{big.Id}"), new UpdateRoleRequest("Bigger", [UsersRead, UsersWrite], big.ConcurrencyStamp), Ct);
        rename.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(rename)).Should().Be("You can only change roles whose permissions you all hold.");

        HttpResponseMessage delete = await manager.DeleteAsync(Url($"/roles/{big.Id}"), Ct);
        delete.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(delete)).Should().Be("You can only change roles whose permissions you all hold.");
        (await admin.GetAsync(Url($"/roles/{big.Id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await manager.PutAsJsonAsync(Url($"/roles/{small.Id}"), new UpdateRoleRequest("Smaller", [UsersRead], small.ConcurrencyStamp), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await manager.DeleteAsync(Url($"/roles/{small.Id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task R3_the_super_admin_role_is_read_only_even_for_a_super_admin()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        RoleResponse superAdmin = (await admin.GetFromJsonAsync<RoleResponse[]>(Url("/roles"), Ct))![0];

        HttpResponseMessage rename = await admin.PutAsJsonAsync(Url($"/roles/{superAdmin.Id}"), new UpdateRoleRequest("boss", superAdmin.Permissions.ToArray(), superAdmin.ConcurrencyStamp), Ct);
        HttpResponseMessage permissions = await admin.PutAsJsonAsync(Url($"/roles/{superAdmin.Id}"), new UpdateRoleRequest(superAdmin.Name, [UsersRead], superAdmin.ConcurrencyStamp), Ct);
        HttpResponseMessage delete = await admin.DeleteAsync(Url($"/roles/{superAdmin.Id}"), Ct);

        foreach (HttpResponseMessage response in new[] { rename, permissions, delete })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(response)).Should().Be("The built-in super-admin role cannot be changed.");
        }

        (await GetRoleAsync(admin, superAdmin.Id)).Permissions.Should().BeEquivalentTo(DeclaredPermissions(factory));
    }

    [Fact]
    public async Task Missing_roles_and_users_return_404_and_a_stale_stamp_returns_409()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid missing = Guid.NewGuid();
        RoleResponse role = await CreateRoleAsync(admin, "Editors", UsersRead);
        Guid userId = await CreateUserAsync(factory, "alice@example.test");

        (await admin.GetAsync(Url($"/roles/{missing}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PutAsJsonAsync(Url($"/roles/{missing}"), new UpdateRoleRequest("x", [], "s"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.DeleteAsync(Url($"/roles/{missing}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(Url($"/users/{missing}/roles"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PutAsJsonAsync(Url($"/users/{missing}/roles"), new SetUserRolesRequest([]), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PutAsJsonAsync(Url($"/users/{userId}/roles"), new SetUserRolesRequest([missing]), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        HttpResponseMessage first = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Editors", [UsersRead, UsersWrite], role.ConcurrencyStamp), Ct);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage stale = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Editors", [], role.ConcurrencyStamp), Ct);
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DetailAsync(stale)).Should().Be("Someone else changed this role. Reload and try again.");
        (await GetRoleAsync(admin, role.Id)).Permissions.Should().Equal(UsersRead, UsersWrite);

        HttpResponseMessage noStamp = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Editors", [], null), Ct);
        noStamp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task R4_assigning_a_role_needs_every_permission_of_that_role()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "assigner@example.test", Access, RolesRead, RolesAssign, UsersRead);
        Guid target = await CreateUserAsync(factory, "target@example.test");
        using HttpClient assigner = await SignInAsync(factory, "assigner@example.test");
        RoleResponse small = await CreateRoleAsync(admin, "Small", UsersRead);
        RoleResponse big = await CreateRoleAsync(admin, "Big", UsersRead, UsersWrite);
        RoleResponse empty = await CreateRoleAsync(admin, "Empty");

        // Escalation attempt: hand out a role that holds more than the assigner has.
        HttpResponseMessage escalate = await assigner.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([big.Id]), Ct);
        escalate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(escalate)).Should().Be("You can only assign or remove roles whose permissions you all hold.");
        (await admin.GetFromJsonAsync<RoleRef[]>(Url($"/users/{target}/roles"), Ct))!.Should().BeEmpty();

        // A role with no permissions needs nothing; a role within their own permissions is fine.
        (await assigner.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([small.Id, empty.Id]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Only changed roles are checked: the target already holds Big (given by an admin), so keeping it is fine,
        // but removing it is not.
        (await admin.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([small.Id, empty.Id, big.Id]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage keep = await assigner.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([small.Id, big.Id]), Ct);
        keep.StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage strip = await assigner.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([small.Id]), Ct);
        strip.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(strip)).Should().Be("You can only assign or remove roles whose permissions you all hold.");
    }

    [Fact]
    public async Task R4_only_a_super_admin_can_assign_or_remove_super_admin()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        // Holds every declared permission through an ordinary role, yet is not a super-admin.
        await CreateUserAsync(factory, "almost@example.test", DeclaredPermissions(factory));
        Guid target = await CreateUserAsync(factory, "target@example.test");
        using HttpClient almost = await SignInAsync(factory, "almost@example.test");
        Guid superAdminId = (await admin.GetFromJsonAsync<RoleResponse[]>(Url("/roles"), Ct))![0].Id;

        HttpResponseMessage assign = await almost.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([superAdminId]), Ct);
        assign.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(assign)).Should().Be("You can only assign or remove roles whose permissions you all hold.");

        // A super-admin can assign it; a non-super-admin still cannot take it away.
        (await admin.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([superAdminId]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage takeAway = await almost.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([]), Ct);
        takeAway.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(takeAway)).Should().Be("You can only assign or remove roles whose permissions you all hold.");
        (await admin.PutAsJsonAsync(Url($"/users/{target}/roles"), new SetUserRolesRequest([]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task R5_you_cannot_change_your_own_roles_but_an_unchanged_set_is_accepted()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        RoleResponse extra = await CreateRoleAsync(admin, "Extra", UsersRead);
        Guid superAdminId = (await admin.GetFromJsonAsync<RoleResponse[]>(Url("/roles"), Ct))![0].Id;

        HttpResponseMessage add = await admin.PutAsJsonAsync(Url($"/users/{adminId}/roles"), new SetUserRolesRequest([superAdminId, extra.Id]), Ct);
        HttpResponseMessage remove = await admin.PutAsJsonAsync(Url($"/users/{adminId}/roles"), new SetUserRolesRequest([]), Ct);

        foreach (HttpResponseMessage response in new[] { add, remove })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(response)).Should().Be("You cannot change your own roles.");
        }

        (await admin.PutAsJsonAsync(Url($"/users/{adminId}/roles"), new SetUserRolesRequest([superAdminId]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task R6_the_last_enabled_super_admin_cannot_lose_the_role()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        Guid otherId = await CreateUserAsync(factory, "other@example.test");
        await AddToRoleAsync(factory, otherId, AdminPermissions.SuperAdminRole);
        using HttpClient other = await SignInAsync(factory, "other@example.test");

        // With two enabled super-admins, one may be demoted.
        HttpResponseMessage demote = await other.PutAsJsonAsync(Url($"/users/{adminId}/roles"), new SetUserRolesRequest([]), Ct);
        demote.StatusCode.Should().Be(HttpStatusCode.OK);
        await AddToRoleAsync(factory, adminId, AdminPermissions.SuperAdminRole);

        // Disable "other" in the database only: their session stays valid until the next security stamp check,
        // so they are a super-admin who no longer counts as enabled, and the admin is the last enabled one.
        await DisableWithoutEndingSessionAsync(factory, otherId);
        HttpResponseMessage last = await other.PutAsJsonAsync(Url($"/users/{adminId}/roles"), new SetUserRolesRequest([]), Ct);

        last.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(last)).Should().Be("At least one enabled super-admin must remain.");
        (await admin.GetFromJsonAsync<RoleRef[]>(Url($"/users/{adminId}/roles"), Ct))!.Should().ContainSingle().Which.IsBuiltIn.Should().BeTrue();
    }

    [Fact]
    public async Task R7_a_role_edit_that_would_remove_your_own_admin_access_is_refused()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (Guid roleId, _) = await SeedRoleAsync(factory, "Ops", Access, RolesRead, RolesWrite, UsersRead);
        Guid userId = await CreateUserAsync(factory, "ops@example.test");
        await AddToRoleAsync(factory, userId, "Ops");
        using HttpClient ops = await SignInAsync(factory, "ops@example.test");
        RoleResponse role = await GetRoleAsync(ops, roleId);

        HttpResponseMessage lockout = await ops.PutAsJsonAsync(Url($"/roles/{roleId}"), new UpdateRoleRequest("Ops", [RolesRead, RolesWrite, UsersRead], role.ConcurrencyStamp), Ct);
        lockout.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(lockout)).Should().Be("This change would remove your own admin access.");
        (await GetRoleAsync(admin, roleId)).Permissions.Should().Contain(Access);

        // Deleting the role you rely on is the same lock-out.
        HttpResponseMessage delete = await ops.DeleteAsync(Url($"/roles/{roleId}"), Ct);
        delete.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(delete)).Should().Be("This change would remove your own admin access.");

        // Removing another permission is fine, and so is dropping admin.access when a second role still grants it.
        HttpResponseMessage other = await ops.PutAsJsonAsync(Url($"/roles/{roleId}"), new UpdateRoleRequest("Ops", [Access, RolesRead, RolesWrite], role.ConcurrencyStamp), Ct);
        other.StatusCode.Should().Be(HttpStatusCode.OK);
        await SeedRoleAsync(factory, "Backup", Access);
        await AddToRoleAsync(factory, userId, "Backup");
        RoleResponse current = (await other.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        HttpResponseMessage allowed = await ops.PutAsJsonAsync(Url($"/roles/{roleId}"), new UpdateRoleRequest("Ops", [RolesRead, RolesWrite], current.ConcurrencyStamp), Ct);
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Permission_changes_take_effect_on_the_next_request()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (Guid roleId, _) = await SeedRoleAsync(factory, "Readers", Access, UsersRead);
        Guid userId = await CreateUserAsync(factory, "reader@example.test");
        await AddToRoleAsync(factory, userId, "Readers");
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        Uri users = new("/api/admin/users", UriKind.Relative);
        (await reader.GetAsync(users, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        RoleResponse role = await GetRoleAsync(admin, roleId);
        (await admin.PutAsJsonAsync(Url($"/roles/{roleId}"), new UpdateRoleRequest("Readers", [Access], role.ConcurrencyStamp), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetAsync(users, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        role = await GetRoleAsync(admin, roleId);
        (await admin.PutAsJsonAsync(Url($"/roles/{roleId}"), new UpdateRoleRequest("Readers", [Access, UsersRead], role.ConcurrencyStamp), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetAsync(users, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Removing the role from the user is just as immediate.
        (await admin.PutAsJsonAsync(Url($"/users/{userId}/roles"), new SetUserRolesRequest([]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetAsync(users, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Users_list_filters_by_role_and_combines_with_search_and_paging()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid alice = await CreateUserAsync(factory, "alice@example.test");
        Guid bob = await CreateUserAsync(factory, "bob@example.test");
        await CreateUserAsync(factory, "carol@example.test");
        RoleResponse auditors = await CreateRoleAsync(admin, "Auditors", UsersRead);
        (await admin.PutAsJsonAsync(Url($"/users/{alice}/roles"), new SetUserRolesRequest([auditors.Id]), Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync(Url($"/users/{bob}/roles"), new SetUserRolesRequest([auditors.Id]), Ct)).EnsureSuccessStatusCode();

        static Uri UsersUrl(string query) => new("/api/admin/users" + query, UriKind.Relative);

        AdminPagedResult<UserResponse> all = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?sort=email&dir=asc"), Ct))!;
        AdminPagedResult<UserResponse> filtered = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?role=Auditors&sort=email&dir=asc"), Ct))!;
        AdminPagedResult<UserResponse> caseInsensitive = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?role=auditors"), Ct))!;
        AdminPagedResult<UserResponse> searched = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?role=Auditors&search=bob"), Ct))!;
        AdminPagedResult<UserResponse> paged = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?role=Auditors&sort=email&dir=asc&pageSize=1&page=2"), Ct))!;
        AdminPagedResult<UserResponse> superAdmins = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?role=super-admin"), Ct))!;
        AdminPagedResult<UserResponse> unknown = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?role=no-such-role"), Ct))!;
        AdminPagedResult<UserResponse> blank = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(UsersUrl("?role="), Ct))!;

        all.TotalCount.Should().Be(4);
        filtered.Items.Select(u => u.Email).Should().Equal("alice@example.test", "bob@example.test");
        filtered.TotalCount.Should().Be(2);
        filtered.Items.Should().OnlyContain(u => u.Roles.Contains("Auditors"));
        caseInsensitive.TotalCount.Should().Be(2);
        searched.Items.Should().ContainSingle().Which.Email.Should().Be("bob@example.test");
        paged.Items.Should().ContainSingle().Which.Email.Should().Be("bob@example.test");
        paged.TotalCount.Should().Be(2);
        paged.TotalPages.Should().Be(2);
        superAdmins.Items.Should().ContainSingle().Which.Email.Should().Be(AdminEmail);
        unknown.Items.Should().BeEmpty();
        unknown.TotalCount.Should().Be(0);
        blank.TotalCount.Should().Be(4);

        HttpResponseMessage tooLong = await admin.GetAsync(UsersUrl("?role=" + new string('a', 257)), Ct);
        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(tooLong, "role")).Should().Equal("Role must be at most 256 characters.");
        (await admin.GetAsync(UsersUrl("?role=" + new string('a', 256)), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Each_access_endpoint_needs_its_own_permission()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "reader@example.test", Access, RolesRead);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        Guid anyId = Guid.NewGuid();

        (await reader.GetAsync(Url("/roles"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Nope", []), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.DeleteAsync(Url($"/roles/{anyId}"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PutAsJsonAsync(Url($"/users/{anyId}/roles"), new SetUserRolesRequest([]), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await CreateUserAsync(factory, "nobody@example.test", Access);
        using HttpClient nobody = await SignInAsync(factory, "nobody@example.test");
        (await nobody.GetAsync(Url("/roles"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await nobody.GetAsync(Url($"/users/{anyId}/roles"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Effective_permissions_list_the_source_roles_and_match_the_permission_service()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (_, string readers) = await SeedRoleAsync(factory, "Readers", Access, UsersRead, "legacy.thing.read");
        (_, string editors) = await SeedRoleAsync(factory, "Editors", UsersRead, UsersWrite);
        Guid mixed = await CreateUserAsync(factory, "mixed@example.test");
        await AddToRoleAsync(factory, mixed, readers);
        await AddToRoleAsync(factory, mixed, editors);
        Guid none = await CreateUserAsync(factory, "none@example.test");
        Guid adminId = await IdOfAsync(factory, AdminEmail);

        EffectivePermissionResponse[] mixedResult = (await admin.GetFromJsonAsync<EffectivePermissionResponse[]>(Url($"/users/{mixed}/effective-permissions"), Ct))!;
        mixedResult.Select(p => p.Name).Should().Equal(Access, UsersRead, UsersWrite);
        mixedResult.Single(p => p.Name == UsersRead).Sources.Should().Equal("Editors", "Readers");
        mixedResult.Single(p => p.Name == UsersWrite).Sources.Should().Equal("Editors");
        mixedResult.Single(p => p.Name == UsersWrite).IsDangerous.Should().BeTrue();
        mixedResult.Single(p => p.Name == UsersRead).DisplayName.Should().Be("View users");

        EffectivePermissionResponse[] superResult = (await admin.GetFromJsonAsync<EffectivePermissionResponse[]>(Url($"/users/{adminId}/effective-permissions"), Ct))!;
        superResult.Should().OnlyContain(p => p.Sources.Count == 1 && p.Sources[0] == "super-admin");
        superResult.Select(p => p.Name).Should().BeEquivalentTo(DeclaredPermissions(factory));
        superResult.Select(p => p.Name).Should().BeInAscendingOrder(StringComparer.Ordinal);

        (await admin.GetFromJsonAsync<EffectivePermissionResponse[]>(Url($"/users/{none}/effective-permissions"), Ct))!.Should().BeEmpty();
        (await admin.GetAsync(Url($"/users/{Guid.NewGuid()}/effective-permissions"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Same answer as the permission service the server authorizes with.
        foreach ((Guid id, EffectivePermissionResponse[] result) in new[] { (mixed, mixedResult), (adminId, superResult), (none, Array.Empty<EffectivePermissionResponse>()) })
        {
            using IServiceScope scope = factory.Services.CreateScope();
            UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            IAdminPermissionService service = scope.ServiceProvider.GetRequiredService<IAdminPermissionService>();
            IReadOnlySet<string> granted = await service.GetGrantedAsync((await users.FindByIdAsync(id.ToString()))!);
            HashSet<string> declared = scope.ServiceProvider.GetRequiredService<IAdminManifest>().Permissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

            // Stale role claims (no module declares them) authorize nothing, so effective permissions leave them out.
            result.Select(p => p.Name).Should().BeEquivalentTo(granted.Where(declared.Contains));
        }
    }

    [Fact]
    public async Task Effective_permissions_need_roles_read()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "nobody@example.test", Access);
        using HttpClient nobody = await SignInAsync(factory, "nobody@example.test");

        (await nobody.GetAsync(Url($"/users/{Guid.NewGuid()}/effective-permissions"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Role_description_is_trimmed_validated_and_fixed_for_super_admin()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage created = await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Described", [], "  Reads things.  "), Ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        RoleResponse role = (await created.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        role.Description.Should().Be("Reads things.");

        (await CreateRoleAsync(admin, "Plain")).Description.Should().BeNull();
        HttpResponseMessage blank = await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Blank", [], "   "), Ct);
        (await blank.Content.ReadFromJsonAsync<RoleResponse>(Ct))!.Description.Should().BeNull();

        HttpResponseMessage tooLong = await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Long", [], new string('x', 257)), Ct);
        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(tooLong, "description")).Should().Equal("Description must be at most 256 characters.");
        (await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Max", [], new string('x', 256)), Ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        HttpResponseMessage updated = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Described", [], role.ConcurrencyStamp, "New text"), Ct);
        RoleResponse after = (await updated.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        after.Description.Should().Be("New text");
        HttpResponseMessage cleared = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Described", [], after.ConcurrencyStamp, ""), Ct);
        RoleResponse clearedRole = (await cleared.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        clearedRole.Description.Should().BeNull();
        HttpResponseMessage longUpdate = await admin.PutAsJsonAsync(Url($"/roles/{role.Id}"), new UpdateRoleRequest("Described", [], clearedRole.ConcurrencyStamp, new string('x', 257)), Ct);
        (await ErrorsAsync(longUpdate, "description")).Should().Equal("Description must be at most 256 characters.");

        (await GetRoleAsync(admin, (await admin.GetFromJsonAsync<RoleResponse[]>(Url("/roles"), Ct))![0].Id)).Description.Should().Be("Built-in role that holds every permission.");
    }

    [Fact]
    public async Task Duplicate_copies_permissions_and_description_but_not_stale_claims_or_members()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid userId = await CreateUserAsync(factory, "alice@example.test");
        RoleResponse source = (await (await admin.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest("Source", [UsersRead, UsersWrite], "Original"), Ct)).Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        await AddToRoleAsync(factory, userId, "Source");
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
            await roles.AddClaimAsync((await roles.FindByIdAsync(source.Id.ToString()))!, new Claim(AdminPermissions.ClaimType, "legacy.thing.read"));
        }

        HttpResponseMessage response = await admin.PostAsJsonAsync(Url($"/roles/{source.Id}/duplicate"), new DuplicateRoleRequest(" Source copy "), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        RoleResponse copy = (await response.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
        response.Headers.Location!.ToString().Should().EndWith($"/api/admin/access/roles/{copy.Id}");
        copy.Id.Should().NotBe(source.Id);
        copy.Name.Should().Be("Source copy");
        copy.Description.Should().Be("Original");
        copy.Permissions.Should().Equal(UsersRead, UsersWrite);
        copy.UnknownPermissions.Should().BeEmpty();
        copy.UserCount.Should().Be(0);
        (await GetRoleAsync(admin, source.Id)).UnknownPermissions.Should().Equal("legacy.thing.read");

        HttpResponseMessage taken = await admin.PostAsJsonAsync(Url($"/roles/{source.Id}/duplicate"), new DuplicateRoleRequest("source COPY"), Ct);
        taken.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(taken, "name")).Should().Equal("A role with this name already exists.");
        (await admin.PostAsJsonAsync(Url($"/roles/{source.Id}/duplicate"), new DuplicateRoleRequest(null), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PostAsJsonAsync(Url($"/roles/{Guid.NewGuid()}/duplicate"), new DuplicateRoleRequest("Whatever"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Duplicate_follows_R3_and_R2_and_needs_roles_write()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "manager@example.test", Access, RolesRead, RolesWrite, UsersRead);
        await CreateUserAsync(factory, "reader@example.test", Access, RolesRead);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        RoleResponse big = await CreateRoleAsync(admin, "Big", UsersRead, UsersWrite);
        RoleResponse small = await CreateRoleAsync(admin, "Small", UsersRead);
        Guid superAdminId = (await admin.GetFromJsonAsync<RoleResponse[]>(Url("/roles"), Ct))![0].Id;

        HttpResponseMessage builtIn = await admin.PostAsJsonAsync(Url($"/roles/{superAdminId}/duplicate"), new DuplicateRoleRequest("Boss"), Ct);
        builtIn.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(builtIn)).Should().Be("The built-in super-admin role cannot be changed.");

        // Escalation attempt: copy a role that holds more than the caller, then own it.
        HttpResponseMessage escalate = await manager.PostAsJsonAsync(Url($"/roles/{big.Id}/duplicate"), new DuplicateRoleRequest("Big copy"), Ct);
        escalate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(escalate)).Should().Be("You can only change roles whose permissions you all hold.");
        (await manager.PostAsJsonAsync(Url($"/roles/{small.Id}/duplicate"), new DuplicateRoleRequest("Small copy"), Ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        (await reader.PostAsJsonAsync(Url($"/roles/{small.Id}/duplicate"), new DuplicateRoleRequest("Nope"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static string[] DeclaredPermissions(DemoHostFactory factory) =>
        factory.Services.GetRequiredService<IAdminManifest>().Permissions.Select(p => p.Name).ToArray();

    private static async Task<RoleResponse> CreateRoleAsync(HttpClient client, string name, params string[] permissions)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(Url("/roles"), new CreateRoleRequest(name, permissions), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
    }

    private static async Task<RoleResponse> GetRoleAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<RoleResponse>(Url($"/roles/{id}"), Ct))!;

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

    private async Task<DemoHostFactory> CreateHostAsync() =>
        new(await postgres.CreateDatabaseAsync(), new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
        });

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Creates a user; with permissions, also a role that holds exactly those (no role otherwise).</summary>
    private static async Task<Guid> CreateUserAsync(WebApplicationFactory<Program> factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();

        var user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = email, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        if (permissions.Length > 0)
        {
            (_, string roleName) = await SeedRoleAsync(factory, "role-" + Guid.NewGuid().ToString("N"), permissions);
            (await users.AddToRoleAsync(user, roleName)).Succeeded.Should().BeTrue();
        }

        return user.Id;
    }

    private static async Task<(Guid Id, string Name)> SeedRoleAsync(WebApplicationFactory<Program> factory, string name, params string[] permissions)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        var role = new AdminRole { Name = name };
        (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
        foreach (string permission in permissions)
        {
            (await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission))).Succeeded.Should().BeTrue();
        }

        return (role.Id, name);
    }

    private static async Task AddToRoleAsync(WebApplicationFactory<Program> factory, Guid userId, string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        (await users.AddToRoleAsync(user, role)).Succeeded.Should().BeTrue();
    }

    private static async Task DisableWithoutEndingSessionAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
    }

    private static async Task<Guid> IdOfAsync(WebApplicationFactory<Program> factory, string email)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        return (await users.FindByEmailAsync(email))!.Id;
    }
}
