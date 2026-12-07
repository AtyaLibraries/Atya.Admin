using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Users;

/// <summary>Passkeys of another user: view them and remove one (for example after the device was lost).</summary>
internal static class UserPasskeysEndpoints
{
    internal static async Task<IResult> ListAsync(Guid id, UserManager<AdminUser> users)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UsersModule.UserNotFound();
        }

        return Results.Ok((await users.GetPasskeysAsync(user).ConfigureAwait(false))
            .OrderBy(p => p.CreatedAt)
            .Select(PasskeyResponse.From)
            .ToList());
    }

    internal static async Task<IResult> RemoveAsync(
        Guid id,
        string passkeyId,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions,
        IAdminAccountEmails emails,
        IAdminAuditContext audit)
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

        UserPasskeyInfo? passkey = PasskeyResponse.TryParseId(passkeyId, out byte[] credentialId)
            ? await users.GetPasskeyAsync(user, credentialId).ConfigureAwait(false)
            : null;
        if (passkey is null)
        {
            return Results.Problem(detail: "The passkey does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");
        }

        IdentityResult removed = await users.RemovePasskeyAsync(user, credentialId).ConfigureAwait(false);
        if (!removed.Succeeded)
        {
            return UsersModule.Failed(removed);
        }

        string passkeyName = PasskeyResponse.From(passkey).Name;
        audit.Change("passkey", passkeyName, null);
        await emails.SendPasskeyChangedAlertAsync(user, added: false, passkeyName).ConfigureAwait(false);
        return Results.NoContent();
    }
}
