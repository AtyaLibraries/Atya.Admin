using System.Security.Claims;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Http;

namespace Atya.Admin.Authorization;

/// <summary>
/// Decides whether the signed-in user may give roles to someone. The Access module registers it (permission <c>access.roles.assign</c>
/// and rule R4: only roles whose permissions the caller holds); modules that hand out roles, such as Users when inviting, ask it.
/// When no module registers one, nobody can assign roles through such a module.
/// </summary>
public interface IAdminRoleAssignmentPolicy
{
    /// <summary>Checks that the caller may assign <paramref name="roles"/>.</summary>
    /// <param name="caller">The signed-in user.</param>
    /// <param name="roles">The roles to assign.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns><see langword="null"/> when allowed; otherwise the error result (403 without the permission, 400 when a role is not held).</returns>
    Task<IResult?> CheckAssignAsync(ClaimsPrincipal caller, IReadOnlyCollection<AdminRole> roles, CancellationToken cancellationToken = default);
}
