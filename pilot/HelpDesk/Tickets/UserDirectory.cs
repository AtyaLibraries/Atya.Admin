using System.Security.Claims;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Tickets;

/// <summary>The users of the platform, read through ASP.NET Core Identity.</summary>
internal sealed class UserDirectory(UserManager<AdminUser> users)
{
    public Guid CurrentUserId(ClaimsPrincipal principal) =>
        Guid.Parse(users.GetUserId(principal) ?? throw new InvalidOperationException("No signed-in user."));

    public Task<AdminUser?> FindByEmailAsync(string email) => users.FindByEmailAsync(email);

    public Task<AdminUser?> FindAsync(Guid id) => users.FindByIdAsync(id.ToString());

    public async Task<IReadOnlyDictionary<Guid, AdminUser>> FindAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        Guid[] wanted = [.. ids.Distinct()];
        return await users.Users.AsNoTracking()
            .Where(u => wanted.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, cancellationToken);
    }

    public static string NameOf(AdminUser user) =>
        string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email ?? user.Id.ToString() : user.DisplayName;
}
