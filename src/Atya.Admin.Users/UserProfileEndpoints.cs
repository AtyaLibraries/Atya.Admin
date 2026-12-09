using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Users;

/// <summary>Custom profile fields: definitions, a user's values and the self-service variant.</summary>
internal static class UserProfileEndpoints
{
    public static IResult DefinitionsAsync(ProfileFieldStore store) =>
        Results.Ok(store.Fields.Select(ProfileFieldStore.ToResponse).ToList());

    public static async Task<IResult> GetAsync(Guid id, UserManager<AdminUser> users, ProfileFieldStore store, CancellationToken cancellationToken)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        return user is null
            ? UsersModule.UserNotFound()
            : Results.Ok(new ProfileValuesResponse(await store.GetAsync(user.Id, null, cancellationToken).ConfigureAwait(false)));
    }

    public static async Task<IResult> SaveAsync(
        Guid id,
        SaveProfileRequest request,
        UserManager<AdminUser> users,
        ClaimsPrincipal principal,
        IAdminPermissionService permissions,
        ProfileFieldStore store,
        IAdminAuditContext audit,
        CancellationToken cancellationToken)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UsersModule.UserNotFound();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        if (await UsersModule.CheckManageAsync(principal, user, users, permissions).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Forbid();
        }

        ProfileSaveResult result = await store.SaveAsync(user.Id, caller.Id, request.Values ?? [], ProfileFieldEditors.Admin, cancellationToken).ConfigureAwait(false);
        if (!result.IsValid)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(result.Errors, StringComparer.Ordinal));
        }

        foreach ((string key, object? old, object? current) in result.Changes)
        {
            audit.Change(key, old, current);
        }

        return Results.Ok(new ProfileValuesResponse(await store.GetAsync(user.Id, null, cancellationToken).ConfigureAwait(false)));
    }

    public static async Task<IResult> GetMineAsync(ClaimsPrincipal principal, UserManager<AdminUser> users, ProfileFieldStore store, CancellationToken cancellationToken)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        return user is null ? Results.Forbid() : Results.Ok(await MineAsync(user, store, cancellationToken).ConfigureAwait(false));
    }

    public static async Task<IResult> SaveMineAsync(
        SaveProfileRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        ProfileFieldStore store,
        IAdminAuditContext audit,
        CancellationToken cancellationToken)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return Results.Forbid();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        ProfileSaveResult result = await store.SaveAsync(user.Id, user.Id, request.Values ?? [], ProfileFieldEditors.User, cancellationToken).ConfigureAwait(false);
        if (!result.IsValid)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(result.Errors, StringComparer.Ordinal));
        }

        foreach ((string key, object? old, object? current) in result.Changes)
        {
            audit.Change(key, old, current);
        }

        return Results.Ok(await MineAsync(user, store, cancellationToken).ConfigureAwait(false));
    }

    private static async Task<MyProfileResponse> MineAsync(AdminUser user, ProfileFieldStore store, CancellationToken cancellationToken)
    {
        IReadOnlyList<ProfileFieldDefinition> editable = store.UserEditable;
        return new MyProfileResponse(
            editable.Select(ProfileFieldStore.ToResponse).ToList(),
            await store.GetAsync(user.Id, editable.ToList(), cancellationToken).ConfigureAwait(false));
    }
}
