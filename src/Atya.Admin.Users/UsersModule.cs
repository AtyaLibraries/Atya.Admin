using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Data.Pagination;
using Atya.Errors.Validation.Abstractions;
using Atya.Errors.Validation.Models;
using Atya.Foundation.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Users;

/// <summary>
/// The "Users" page and API: list, create, edit, disable and enable users, reset passwords.
/// Register with <c>admin.AddModule&lt;UsersModule&gt;()</c>.
/// </summary>
public sealed class UsersModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "users";

    /// <summary>View users.</summary>
    public const string ReadPermission = "users.read";

    /// <summary>View and edit account internals (every user column and user claims).</summary>
    public const string AdvancedPermission = "users.advanced";

    /// <summary>Create, edit, disable and reset passwords of users.</summary>
    public const string WritePermission = "users.write";

    /// <summary>Delete users permanently.</summary>
    public const string DeletePermission = "users.delete";

    /// <summary>View the security report.</summary>
    public const string SecurityReadPermission = "users.security.read";

    /// <summary>Setting: days without sign-in after which an account counts as unused in the security report.</summary>
    public const string UnusedDaysSetting = "users.security.unused-days";

    /// <summary>Setting: page size of the user list when the request gives none.</summary>
    public const string DefaultPageSizeSetting = "users.list.default-page-size";

    internal const string ManageOnlyHeld = "You can only manage users whose permissions you all hold.";
    internal const string CannotDeleteSelf = "You cannot delete your own account.";
    internal const string CannotDisableSelf = "You cannot disable your own account.";
    internal const string LastSuperAdmin = "At least one enabled super-admin must remain.";
    internal const string UnlockDisabled = "This account is disabled. Enable it instead.";

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "Users");

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddDbContext<ProfileDbContext>((provider, options) =>
            AdminDatabase.Configure(options, provider, ProfileDbContext.Schema));
        services.AddSingleton<IAdminModuleDatabase, ProfileModuleDatabase>();
        services.AddScoped<ProfileFieldStore>();
        services.AddScoped<IValidator<UserInput>, UserInputValidator>();
        services.AddSingleton<IValidator<ListUsersQuery>, ListUsersQueryValidator>();
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.Permission(new PermissionDefinition(ReadPermission, "View users"));
        contributions.Permission(new PermissionDefinition(WritePermission, "Manage users", IsDangerous: true));
        contributions.Permission(new PermissionDefinition(DeletePermission, "Delete users", IsDangerous: true));
        contributions.Permission(new PermissionDefinition(AdvancedPermission, "View and edit account internals", IsDangerous: true));
        contributions.Permission(new PermissionDefinition(SecurityReadPermission, "View the security report", IsDangerous: true));
        contributions.Setting(new SettingDefinition(
            UnusedDaysSetting,
            "Unused after (days)",
            SettingType.Integer,
            90L,
            Description: "An enabled account that has not signed in for this many days is listed as unused in the security report.",
            Group: "Security report",
            Min: 7,
            Max: 3650));
        contributions.Setting(new SettingDefinition(
            DefaultPageSizeSetting,
            "Default page size",
            SettingType.Integer,
            20L,
            Description: "How many users the list shows per page when no page size is requested.",
            Group: "List",
            Min: 5,
            Max: 100));
        contributions.Navigation(new NavigationItem("users.list", "Users", "/users", Icon: "users", Group: "Access", Order: 10, Permission: ReadPermission));
        contributions.Navigation(new NavigationItem("users.security", "Security report", "/security-report", Icon: "shield-alert", Group: "Access", Order: 30, Permission: SecurityReadPermission));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/", ListAsync).RequirePermission(ReadPermission);
        group.MapGet("/summary", UserSecurityEndpoints.SummaryAsync).RequirePermission(ReadPermission);
        group.MapGet("/security-report", UserSecurityEndpoints.ReportAsync).RequirePermission(SecurityReadPermission);
        group.MapGet("/security-report/{section}", UserSecurityEndpoints.SectionAsync).RequirePermission(SecurityReadPermission);
        group.MapGet("/profile-fields", UserProfileEndpoints.DefinitionsAsync).RequirePermission(ReadPermission);
        group.MapGet("/me/profile", UserProfileEndpoints.GetMineAsync).AllowSelfService("Acts only on the signed-in user's own profile.");
        group.MapPut("/me/profile", UserProfileEndpoints.SaveMineAsync).AllowSelfService("Acts only on the signed-in user's own profile.").Audited("users.profile.self-update");
        group.MapGet("/{id:guid}", GetAsync).RequirePermission(ReadPermission);
        group.MapGet("/{id:guid}/profile", UserProfileEndpoints.GetAsync).RequirePermission(ReadPermission);
        group.MapPut("/{id:guid}/profile", UserProfileEndpoints.SaveAsync).RequirePermission(WritePermission).Audited("users.profile.update");
        group.MapPost("/", CreateAsync).RequirePermission(WritePermission).Audited("users.create");
        group.MapPost("/invite", UserInvitationEndpoints.InviteAsync).RequirePermission(WritePermission).Audited("users.invite");
        group.MapPost("/{id:guid}/invite/resend", UserInvitationEndpoints.ResendAsync).RequirePermission(WritePermission).Audited("users.invite.resend");
        group.MapPost("/{id:guid}/invite/revoke", UserInvitationEndpoints.RevokeAsync).RequirePermission(WritePermission).Audited("users.invite.revoke");
        group.MapPost("/{id:guid}/email/send-verification", UserInvitationEndpoints.SendVerificationAsync).RequirePermission(WritePermission).Audited("users.email.send-verification");
        group.MapPut("/{id:guid}", UpdateAsync).RequirePermission(WritePermission).Audited("users.update");
        group.MapDelete("/{id:guid}", DeleteAsync).RequirePermission(DeletePermission).Audited("users.delete");
        group.MapPost("/{id:guid}/disable", DisableAsync).RequirePermission(WritePermission).Audited("users.disable");
        group.MapPost("/{id:guid}/enable", EnableAsync).RequirePermission(WritePermission).Audited("users.enable");
        group.MapPost("/{id:guid}/reset-password", ResetPasswordAsync).RequirePermission(WritePermission).Audited("users.reset-password");
        group.MapPost("/{id:guid}/revoke-sessions", RevokeSessionsAsync).RequirePermission(WritePermission).Audited("users.revoke-sessions");
        group.MapPost("/{id:guid}/unlock", UnlockAsync).RequirePermission(WritePermission).Audited("users.unlock");
        group.MapGet("/{id:guid}/account", UserAccountEndpoints.GetAsync).RequirePermission(AdvancedPermission);
        group.MapPut("/{id:guid}/account", UserAccountEndpoints.UpdateAsync).RequirePermission(AdvancedPermission).Audited("users.account.update");
        group.MapGet("/{id:guid}/passkeys", UserPasskeysEndpoints.ListAsync).RequirePermission(AdvancedPermission);
        group.MapDelete("/{id:guid}/passkeys/{passkeyId}", UserPasskeysEndpoints.RemoveAsync).RequirePermission(AdvancedPermission).Audited("users.passkeys.remove");
        group.MapGet("/{id:guid}/sessions", UserSessionsEndpoints.ListAsync).RequirePermission(AdvancedPermission);
        group.MapDelete("/{id:guid}/sessions/{sessionId:guid}", UserSessionsEndpoints.RevokeAsync).RequirePermission(AdvancedPermission).Audited("users.sessions.revoke");
        group.MapGet("/{id:guid}/claims", UserClaimsEndpoints.ListAsync).RequirePermission(AdvancedPermission);
        group.MapPost("/{id:guid}/claims", UserClaimsEndpoints.AddAsync).RequirePermission(AdvancedPermission).Audited("users.claims.add");
        group.MapPut("/{id:guid}/claims", UserClaimsEndpoints.ReplaceAsync).RequirePermission(AdvancedPermission).Audited("users.claims.replace");
        group.MapPost("/{id:guid}/claims/remove", UserClaimsEndpoints.RemoveAsync).RequirePermission(AdvancedPermission).Audited("users.claims.remove");
    }

    internal static async Task<IResult> ListAsync(
        UserManager<AdminUser> users,
        IValidator<ListUsersQuery> validator,
        TimeProvider time,
        IAdminSettings settings,
        ProfileFieldStore profile,
        CancellationToken cancellationToken,
        int page = PageRequest.DefaultPageNumber,
        int? pageSize = null,
        string? search = null,
        string? sort = null,
        string? dir = null,
        string? role = null,
        string? field = null,
        string? fieldValue = null)
    {
        int effectivePageSize = pageSize ?? await settings.GetAsync<int>(DefaultPageSizeSetting, cancellationToken).ConfigureAwait(false);
        ValidationResult validation = await validator.ValidateAsync(new ListUsersQuery(page, effectivePageSize, search, sort, dir, role), cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return Results.ValidationProblem(ValidationMapping.ToErrors(validation));
        }

        if (profile.ValidateFilter(field, fieldValue) is { } badFilter)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { [badFilter.Key] = [badFilter.Error] });
        }

        PageRequest request = PageRequest.Create(page, effectivePageSize).Value;

        IQueryable<AdminUser> query = users.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string pattern = "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(u => EF.Functions.ILike(u.Email!, pattern, "\\") || EF.Functions.ILike(u.DisplayName!, pattern, "\\"));
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            // An unknown role has no members, so the page is empty.
            IList<AdminUser> members = await users.GetUsersInRoleAsync(role.Trim()).ConfigureAwait(false);
            Guid[] memberIds = members.Select(m => m.Id).ToArray();
            query = query.Where(u => memberIds.Contains(u.Id));
        }

        if (await profile.MatchingUsersAsync(field, fieldValue, cancellationToken).ConfigureAwait(false) is { } matching)
        {
            query = query.Where(u => matching.Contains(u.Id));
        }

        bool descending = dir is null
            ? string.Equals(sort ?? "createdAt", "createdAt", StringComparison.OrdinalIgnoreCase)
            : string.Equals(dir, "desc", StringComparison.OrdinalIgnoreCase);

        query = Order(query, sort ?? "createdAt", descending);

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<AdminUser> rows = await query.Skip((int)request.LongOffset).Take(request.PageSize).ToListAsync(cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = time.GetUtcNow();
        Dictionary<Guid, Dictionary<string, object?>> profiles = await profile.GetForListAsync(rows.Select(r => r.Id).ToList(), cancellationToken).ConfigureAwait(false);
        var items = new List<UserResponse>(rows.Count);
        foreach (AdminUser row in rows)
        {
            items.Add(UserMapping.ToResponse(row, await RolesOfAsync(users, row).ConfigureAwait(false), now) with { Profile = profiles[row.Id] });
        }

        Result<PagedResult<UserResponse>> paged = PagedResult.Create<UserResponse>(items, request, total);
        PagedResult<UserResponse> result = paged.Value;
        return Results.Ok(new UserPageResponse(items, result.PageNumber, result.PageSize, result.TotalCount, result.TotalPages));
    }

    internal static async Task<IResult> GetAsync(Guid id, UserManager<AdminUser> users, TimeProvider time)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        return user is null ? UserNotFound() : Results.Ok(await ToResponseAsync(users, user, time).ConfigureAwait(false));
    }

    internal static async Task<IResult> CreateAsync(
        CreateUserRequest request,
        UserManager<AdminUser> users,
        IValidator<UserInput> validator,
        IAdminAuditContext audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ValidationResult validation = await validator.ValidateAsync(new UserInput(null, request.Email, request.DisplayName), cancellationToken).ConfigureAwait(false);
        Dictionary<string, string[]> errors = ValidationMapping.ToErrors(validation);

        if (string.IsNullOrEmpty(request.Password))
        {
            errors["password"] = ["Enter a password."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        string email = request.Email!.Trim();
        audit.Target("user", null, email);
        var user = new AdminUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = request.DisplayName!.Trim(),
            CreatedAt = time.GetUtcNow(),
            LockoutEnabled = true,
        };

        IdentityResult created = await users.CreateAsync(user, request.Password!).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            return Results.ValidationProblem(ValidationMapping.ToErrors(created.Errors, "password"));
        }

        audit.Target("user", user.Id.ToString(), email);
        audit.Change("email", null, email);
        audit.Change("displayName", null, user.DisplayName);
        return Results.Created($"/api/admin/users/{user.Id}", await ToResponseAsync(users, user, time).ConfigureAwait(false));
    }

    internal static async Task<IResult> UpdateAsync(
        Guid id,
        UpdateUserRequest request,
        UserManager<AdminUser> users,
        ClaimsPrincipal principal,
        IAdminPermissionService permissions,
        IValidator<UserInput> validator,
        IAdminAccountEmails emails,
        IAdminAuditContext audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);

        if (await CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        ValidationResult validation = await validator.ValidateAsync(new UserInput(id, request.Email, request.DisplayName), cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return Results.ValidationProblem(ValidationMapping.ToErrors(validation));
        }

        string email = request.Email!.Trim();
        string? oldEmail = user.Email;
        string? oldDisplayName = user.DisplayName;
        bool emailChanged = !string.Equals(oldEmail, email, StringComparison.OrdinalIgnoreCase);
        user.Email = email;
        user.UserName = email;
        user.DisplayName = request.DisplayName!.Trim();
        if (emailChanged)
        {
            user.EmailConfirmed = false; // the new address is unproven until its owner follows the link
        }

        IdentityResult updated = await users.UpdateAsync(user).ConfigureAwait(false);
        if (updated.Succeeded)
        {
            audit.Target("user", user.Id.ToString(), email);
            if (!string.Equals(oldEmail, email, StringComparison.Ordinal))
            {
                audit.Change("email", oldEmail, email);
            }

            if (!string.Equals(oldDisplayName, user.DisplayName, StringComparison.Ordinal))
            {
                audit.Change("displayName", oldDisplayName, user.DisplayName);
            }

            if (emailChanged)
            {
                await UserInvitationEndpoints.SendToNewAddressAsync(principal, user, users, emails).ConfigureAwait(false);
            }
        }

        return updated.Succeeded
            ? Results.Ok(await ToResponseAsync(users, user, time).ConfigureAwait(false))
            : Results.ValidationProblem(ValidationMapping.ToErrors(updated.Errors, "email"));
    }

    internal static async Task<IResult> DeleteAsync(Guid id, ClaimsPrincipal principal, UserManager<AdminUser> users, IAdminPermissionService permissions, IAdminAuditContext audit, ProfileFieldStore profile, CancellationToken cancellationToken)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        if (string.Equals(users.GetUserId(principal), id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return RuleViolation(CannotDeleteSelf);
        }

        if (await IsLastEnabledSuperAdminAsync(users, user).ConfigureAwait(false))
        {
            return RuleViolation(LastSuperAdmin);
        }

        // Removes the user's claims, roles, logins and tokens with them.
        IdentityResult result = await users.DeleteAsync(user).ConfigureAwait(false);
        if (result.Succeeded)
        {
            await profile.DeleteForUserAsync(user.Id, cancellationToken).ConfigureAwait(false);
        }

        return result.Succeeded ? Results.NoContent() : Failed(result);
    }

    internal static async Task<IResult> DisableAsync(Guid id, ClaimsPrincipal principal, UserManager<AdminUser> users, IAdminPermissionService permissions, IAdminAccountEmails emails, IAdminAuditContext audit)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        if (string.Equals(users.GetUserId(principal), id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return RuleViolation(CannotDisableSelf);
        }

        if (await IsLastEnabledSuperAdminAsync(users, user).ConfigureAwait(false))
        {
            return RuleViolation(LastSuperAdmin);
        }

        bool wasDisabled = UserMapping.IsDisabled(user);
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        IdentityResult result = await users.UpdateAsync(user).ConfigureAwait(false);
        if (result.Succeeded)
        {
            // Ends the user's existing sessions at their next security stamp check.
            result = await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        }

        if (result.Succeeded)
        {
            audit.Change("isDisabled", wasDisabled, true);
            if (!wasDisabled)
            {
                await emails.SendAccountDisabledAlertAsync(user).ConfigureAwait(false);
            }
        }

        return result.Succeeded ? Results.NoContent() : Failed(result);
    }

    internal static async Task<IResult> EnableAsync(Guid id, UserManager<AdminUser> users, ClaimsPrincipal principal, IAdminPermissionService permissions, IAdminAuditContext audit)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        bool wasDisabled = UserMapping.IsDisabled(user);
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        IdentityResult result = await users.UpdateAsync(user).ConfigureAwait(false);
        if (result.Succeeded)
        {
            audit.Change("isDisabled", wasDisabled, false);
        }

        return result.Succeeded ? Results.NoContent() : Failed(result);
    }

    internal static async Task<IResult> ResetPasswordAsync(Guid id, ResetPasswordRequest request, UserManager<AdminUser> users, ClaimsPrincipal principal, IAdminPermissionService permissions, IAdminAccountEmails emails, IAdminAuditContext audit)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        if (string.IsNullOrEmpty(request.NewPassword))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["newPassword"] = ["Enter a new password."] });
        }

        string token = await users.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
        IdentityResult result = await users.ResetPasswordAsync(user, token, request.NewPassword).ConfigureAwait(false);
        if (result.Succeeded)
        {
            audit.Note("Password reset by an administrator"); // never the password itself
            await emails.SendPasswordChangedAlertAsync(user).ConfigureAwait(false);
        }

        return result.Succeeded
            ? Results.NoContent() // ResetPasswordAsync also updates the security stamp.
            : Results.ValidationProblem(ValidationMapping.ToErrors(result.Errors, "newPassword"));
    }

    internal static async Task<IResult> RevokeSessionsAsync(Guid id, UserManager<AdminUser> users, ClaimsPrincipal principal, IAdminPermissionService permissions, AdminSessionStore sessions, IAdminAuditContext audit)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        // Ends the sessions on their next request (records) and at the next security stamp check.
        await sessions.RevokeAllAsync(user.Id, AdminSessionStore.RevokedAll).ConfigureAwait(false);
        IdentityResult result = await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        if (result.Succeeded)
        {
            audit.Note("Ended all sessions of the user");
        }

        return result.Succeeded ? Results.NoContent() : Failed(result);
    }

    internal static async Task<IResult> UnlockAsync(Guid id, UserManager<AdminUser> users, ClaimsPrincipal principal, IAdminPermissionService permissions, IAdminAuditContext audit, TimeProvider time)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        if (UserMapping.IsDisabled(user))
        {
            return RuleViolation(UnlockDisabled);
        }

        bool wasLocked = user.LockoutEnd is { } lockEnd && lockEnd > time.GetUtcNow();
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        IdentityResult result = await users.UpdateAsync(user).ConfigureAwait(false);
        if (result.Succeeded)
        {
            audit.Note(wasLocked ? "Cleared the lockout" : "Reset the failed sign-in count");
        }

        return result.Succeeded ? Results.NoContent() : Failed(result);
    }

    private static IQueryable<AdminUser> Order(IQueryable<AdminUser> query, string sort, bool descending) =>
        (sort.ToUpperInvariant(), descending) switch
        {
            ("EMAIL", false) => query.OrderBy(u => u.NormalizedEmail).ThenBy(u => u.Id),
            ("EMAIL", true) => query.OrderByDescending(u => u.NormalizedEmail).ThenBy(u => u.Id),
            ("DISPLAYNAME", false) => query.OrderBy(u => u.DisplayName).ThenBy(u => u.Id),
            ("DISPLAYNAME", true) => query.OrderByDescending(u => u.DisplayName).ThenBy(u => u.Id),
            ("LASTSIGNINAT", false) => query.OrderBy(u => u.LastSignInAt == null).ThenBy(u => u.LastSignInAt).ThenBy(u => u.Id),
            ("LASTSIGNINAT", true) => query.OrderBy(u => u.LastSignInAt == null).ThenByDescending(u => u.LastSignInAt).ThenBy(u => u.Id),
            (_, false) => query.OrderBy(u => u.CreatedAt).ThenBy(u => u.Id),
            _ => query.OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id),
        };

    private static async Task<IReadOnlyList<string>> RolesOfAsync(UserManager<AdminUser> users, AdminUser user) =>
        (await users.GetRolesAsync(user).ConfigureAwait(false)).Order(StringComparer.Ordinal).ToList();

    private static async Task<UserResponse> ToResponseAsync(UserManager<AdminUser> users, AdminUser user, TimeProvider time) =>
        UserMapping.ToResponse(user, await RolesOfAsync(users, user).ConfigureAwait(false), time.GetUtcNow());

    /// <summary>True when <paramref name="user"/> is an enabled super-admin and no other enabled super-admin exists.</summary>
    internal static async Task<bool> IsLastEnabledSuperAdminAsync(UserManager<AdminUser> users, AdminUser user)
    {
        if (UserMapping.IsDisabled(user) || !await users.IsInRoleAsync(user, AdminPermissions.SuperAdminRole).ConfigureAwait(false))
        {
            return false;
        }

        IList<AdminUser> superAdmins = await users.GetUsersInRoleAsync(AdminPermissions.SuperAdminRole).ConfigureAwait(false);
        return !superAdmins.Any(u => u.Id != user.Id && !UserMapping.IsDisabled(u));
    }

    /// <summary>
    /// R10: a caller may only change users whose permissions they all hold; a super-admin target needs a super-admin caller.
    /// Returns the error result, or <see langword="null"/> when allowed. Acting on yourself always passes.
    /// </summary>
    internal static async Task<IResult?> CheckManageAsync(
        ClaimsPrincipal principal,
        AdminUser target,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions)
    {
        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Forbid();
        }

        if (caller.Id == target.Id)
        {
            return null;
        }

        // A super-admin may manage everyone (the other rules still apply).
        if (await users.IsInRoleAsync(caller, AdminPermissions.SuperAdminRole).ConfigureAwait(false))
        {
            return null;
        }

        if (await users.IsInRoleAsync(target, AdminPermissions.SuperAdminRole).ConfigureAwait(false))
        {
            return RuleViolation(ManageOnlyHeld);
        }

        IReadOnlySet<string> held = await permissions.GetGrantedAsync(caller).ConfigureAwait(false);
        IReadOnlySet<string> targetHolds = await permissions.GetGrantedAsync(target).ConfigureAwait(false);
        return targetHolds.IsSubsetOf(held) ? null : RuleViolation(ManageOnlyHeld);
    }

    internal static IResult UserNotFound() =>
        Results.Problem(detail: "The user does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");

    internal static IResult RuleViolation(string detail) =>
        Results.Problem(detail: detail, statusCode: StatusCodes.Status400BadRequest, title: "The request breaks a rule");

    internal static IResult Failed(IdentityResult result) =>
        Results.Problem(detail: string.Join(' ', result.Errors.Select(e => e.Description)), statusCode: StatusCodes.Status400BadRequest);
}
