using System.Security.Claims;
using Atya.Admin.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Identity;

/// <summary>Sign-in request.</summary>
public sealed record LoginRequest(string? Email, string? Password, bool RememberMe = false);

/// <summary>The signed-in user and what they may do.</summary>
public sealed record CurrentUserResponse(Guid Id, string Email, string DisplayName, IReadOnlyCollection<string> Permissions);

/// <summary>
/// <c>/api/admin/auth</c>: login, logout and the current session.
/// </summary>
internal static class AuthEndpoints
{
    private const string InvalidCredentials = "Invalid email or password.";

    public static void Map(RouteGroupBuilder api)
    {
        RouteGroupBuilder auth = api.MapGroup("/auth");

        auth.MapPost("/login", LoginAsync).AllowAnonymous();
        auth.MapPost("/logout", LogoutAsync);
        auth.MapGet("/me", MeAsync);
    }

    internal static async Task<Results<Ok<CurrentUserResponse>, ValidationProblem, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn,
        IAdminPermissionService permissions,
        TimeProvider time)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            errors["email"] = ["Enter your email."];
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            errors["password"] = ["Enter your password."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        AdminUser? user = await users.FindByEmailAsync(request.Email!).ConfigureAwait(false);
        if (user is null)
        {
            return Unauthorized(InvalidCredentials);
        }

        SignInResult result = await signIn.PasswordSignInAsync(user, request.Password!, request.RememberMe, lockoutOnFailure: true)
            .ConfigureAwait(false);

        if (result.IsLockedOut)
        {
            // A disabled account (locked out forever) is only reported to someone who knows the password,
            // so the message cannot be used to find out which emails exist or are disabled.
            if (user.LockoutEnd == DateTimeOffset.MaxValue)
            {
                return await users.CheckPasswordAsync(user, request.Password!).ConfigureAwait(false)
                    ? Unauthorized("This account is disabled.")
                    : Unauthorized(InvalidCredentials);
            }

            return Unauthorized("This account is locked after too many failed attempts. Try again later.");
        }

        if (!result.Succeeded)
        {
            return Unauthorized(InvalidCredentials);
        }

        user.LastSignInAt = time.GetUtcNow();
        await users.UpdateAsync(user).ConfigureAwait(false);

        return TypedResults.Ok(ToResponse(user, await permissions.GetGrantedAsync(user).ConfigureAwait(false)));
    }

    internal static async Task<NoContent> LogoutAsync(SignInManager<AdminUser> signIn)
    {
        await signIn.SignOutAsync().ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<CurrentUserResponse>, UnauthorizedHttpResult>> MeAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        return user is null
            ? TypedResults.Unauthorized()
            : TypedResults.Ok(ToResponse(user, await permissions.GetGrantedAsync(user).ConfigureAwait(false)));
    }

    internal static CurrentUserResponse ToResponse(AdminUser user, IReadOnlySet<string> permissions) =>
        new(user.Id, user.Email ?? string.Empty, user.DisplayName ?? user.Email ?? string.Empty, permissions.Order(StringComparer.Ordinal).ToList());

    private static ProblemHttpResult Unauthorized(string detail) =>
        TypedResults.Problem(detail: detail, statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in failed");
}
