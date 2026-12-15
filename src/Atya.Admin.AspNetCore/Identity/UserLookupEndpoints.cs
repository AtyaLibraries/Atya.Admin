using Atya.Admin.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Identity;

/// <summary>
/// <c>GET /api/admin/users/lookup</c>: the search behind user pickers. Part of the core, so it works without the Users module,
/// and open to every administrator: whoever fills in a form may need to pick a colleague.
/// With <c>id</c> it returns that one user, disabled or not, so a form can show who is already chosen.
/// </summary>
internal static class UserLookupEndpoints
{
    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/users/lookup", LookupAsync).RequirePermission(AdminPermissions.AdminAccess);

    internal static async Task<Ok<List<Item>>> LookupAsync(
        IAdminUsers users,
        CancellationToken cancellationToken,
        string? search = null,
        string? permission = null,
        int take = 20,
        Guid? id = null)
    {
        IReadOnlyList<AdminUserInfo> found = id is { } userId
            ? await users.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false) is { } user ? [user] : []
            : await users.SearchAsync(search, take, permission, enabledOnly: true, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(found.Select(u => new Item(u.Id, u.DisplayName, u.Email)).ToList());
    }

    internal sealed record Item(Guid Id, string DisplayName, string? Email);
}
