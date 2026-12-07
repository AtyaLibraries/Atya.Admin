using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Users;

/// <summary>A row of <c>AspNetUserClaims</c>; <paramref name="IsReserved"/> rows are managed by the platform.</summary>
public sealed record UserClaim(string Type, string Value, bool IsReserved);

/// <summary>Body of <c>POST /api/admin/users/{id}/claims</c> and <c>POST /api/admin/users/{id}/claims/remove</c>.</summary>
public sealed record UserClaimRequest(string? Type, string? Value);

/// <summary>Body of <c>PUT /api/admin/users/{id}/claims</c>.</summary>
public sealed record ReplaceUserClaimRequest(string? CurrentType, string? CurrentValue, string? Type, string? Value);

internal static class UserClaimsEndpoints
{
    internal const int MaxTypeLength = 256;
    internal const int MaxValueLength = 1024;
    internal const string Reserved = "This claim type is managed by the platform.";
    internal const string Duplicate = "This claim already exists.";

    private static readonly string[] ReservedTypes =
    [
        ClaimTypes.Role,
        ClaimTypes.NameIdentifier,
        ClaimTypes.Name,
        ClaimTypes.Email,
        "AspNet.Identity.SecurityStamp",
        "amr",
    ];

    internal static bool IsReserved(string type) =>
        type.StartsWith("atya.", StringComparison.OrdinalIgnoreCase)
        || ReservedTypes.Contains(type, StringComparer.OrdinalIgnoreCase);

    internal static async Task<IResult> ListAsync(Guid id, UserManager<AdminUser> users)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return UsersModule.UserNotFound();
        }

        IList<Claim> claims = await users.GetClaimsAsync(user).ConfigureAwait(false);
        return Results.Ok(claims
            .OrderBy(c => c.Type, StringComparer.Ordinal)
            .ThenBy(c => c.Value, StringComparer.Ordinal)
            .Select(ToModel)
            .ToList());
    }

    internal static async Task<IResult> AddAsync(Guid id, UserClaimRequest request, UserManager<AdminUser> users, ClaimsPrincipal principal, IAdminPermissionService permissions, IAdminAuditContext audit)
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

        Dictionary<string, string[]> errors = Validate(request.Type, request.Value, "type", "value");
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var claim = new Claim(request.Type!, request.Value!);
        if (Exists(await users.GetClaimsAsync(user).ConfigureAwait(false), claim))
        {
            return ValueError(Duplicate);
        }

        IdentityResult result = await users.AddClaimAsync(user, claim).ConfigureAwait(false);
        if (result.Succeeded)
        {
            audit.Change("claim", null, Describe(claim));
        }

        return result.Succeeded
            ? Results.Created($"/api/admin/users/{id}/claims", ToModel(claim))
            : UsersModule.Failed(result);
    }

    internal static async Task<IResult> ReplaceAsync(Guid id, ReplaceUserClaimRequest request, UserManager<AdminUser> users, ClaimsPrincipal principal, IAdminPermissionService permissions, IAdminAuditContext audit)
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

        Dictionary<string, string[]> errors = Validate(request.Type, request.Value, "type", "value");
        foreach ((string field, string[] messages) in Validate(request.CurrentType, request.CurrentValue, "currentType", "currentValue", checkReserved: false))
        {
            errors[field] = messages;
        }

        // The current claim being reserved is reported on "type", as the form shows it there.
        if (!string.IsNullOrWhiteSpace(request.CurrentType) && IsReserved(request.CurrentType.Trim()))
        {
            errors["type"] = [Reserved];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var current = new Claim(request.CurrentType!, request.CurrentValue!);
        var replacement = new Claim(request.Type!, request.Value!);
        IList<Claim> existing = await users.GetClaimsAsync(user).ConfigureAwait(false);
        if (!Exists(existing, current))
        {
            return ClaimNotFound();
        }

        if (!Same(current, replacement))
        {
            if (Exists(existing, replacement))
            {
                return ValueError(Duplicate);
            }

            IdentityResult result = await users.ReplaceClaimAsync(user, current, replacement).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return UsersModule.Failed(result);
            }

            audit.Change("claim", Describe(current), Describe(replacement));
        }

        return Results.Ok(ToModel(replacement));
    }

    internal static async Task<IResult> RemoveAsync(Guid id, UserClaimRequest request, UserManager<AdminUser> users, ClaimsPrincipal principal, IAdminPermissionService permissions, IAdminAuditContext audit)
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

        Dictionary<string, string[]> errors = Validate(request.Type, request.Value, "type", "value");
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var claim = new Claim(request.Type!, request.Value!);
        if (!Exists(await users.GetClaimsAsync(user).ConfigureAwait(false), claim))
        {
            return ClaimNotFound();
        }

        IdentityResult result = await users.RemoveClaimAsync(user, claim).ConfigureAwait(false);
        if (result.Succeeded)
        {
            audit.Change("claim", Describe(claim), null);
        }

        return result.Succeeded ? Results.NoContent() : UsersModule.Failed(result);
    }

    private static Dictionary<string, string[]> Validate(string? type, string? value, string typeField, string valueField, bool checkReserved = true)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(type))
        {
            errors[typeField] = ["Enter a claim type."];
        }
        else if (type.Length > MaxTypeLength)
        {
            errors[typeField] = [$"Claim type must be at most {MaxTypeLength} characters."];
        }
        else if (type.Any(char.IsWhiteSpace))
        {
            errors[typeField] = ["Claim type cannot contain spaces."];
        }
        else if (checkReserved && IsReserved(type))
        {
            errors[typeField] = [Reserved];
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            errors[valueField] = ["Enter a claim value."];
        }
        else if (value.Length > MaxValueLength)
        {
            errors[valueField] = [$"Claim value must be at most {MaxValueLength} characters."];
        }

        return errors;
    }

    private static string Describe(Claim claim) => claim.Type + "=" + claim.Value;

    private static UserClaim ToModel(Claim claim) => new(claim.Type, claim.Value, IsReserved(claim.Type));

    private static bool Same(Claim a, Claim b) =>
        string.Equals(a.Type, b.Type, StringComparison.Ordinal) && string.Equals(a.Value, b.Value, StringComparison.Ordinal);

    private static bool Exists(IEnumerable<Claim> claims, Claim claim) => claims.Any(c => Same(c, claim));

    private static IResult ValueError(string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["value"] = [message] });

    private static IResult ClaimNotFound() =>
        Results.Problem(detail: "The claim does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");
}
