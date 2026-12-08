using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Users;

/// <summary>Sessions of another user: see where they are signed in and end one session.</summary>
internal static class UserSessionsEndpoints
{
    internal static async Task<IResult> ListAsync(Guid id, ClaimsPrincipal principal, UserManager<AdminUser> users, AdminSessionStore sessions)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UsersModule.UserNotFound();
        }

        // Only the caller's own current session is "current"; for anyone else's list no row is.
        Guid? current = string.Equals(users.GetUserId(principal), id.ToString(), StringComparison.OrdinalIgnoreCase)
            ? AdminSessionStore.GetSessionId(principal)
            : null;
        return Results.Ok(await sessions.ListActiveAsync(user.Id, current).ConfigureAwait(false));
    }

    internal static async Task<IResult> RevokeAsync(
        Guid id,
        Guid sessionId,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions,
        AdminSessionStore sessions,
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

        if (AdminSessionStore.GetSessionId(principal) == sessionId)
        {
            return Results.Problem(detail: "Use Sign out to end the session you are using.", statusCode: StatusCodes.Status400BadRequest, title: "The request breaks a rule");
        }

        AdminSessionRecord? session = await sessions.FindActiveAsync(user.Id, sessionId).ConfigureAwait(false);
        if (session is null)
        {
            return Results.Problem(detail: "Session not found.", statusCode: StatusCodes.Status404NotFound, title: "Not found");
        }

        await sessions.RevokeAsync(sessionId, AdminSessionStore.Revoked).ConfigureAwait(false);
        audit.Note(AdminSessionStore.FormatNote(session));
        return Results.NoContent();
    }
}
