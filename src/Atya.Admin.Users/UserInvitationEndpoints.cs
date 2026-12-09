using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Errors.Validation.Abstractions;
using Atya.Errors.Validation.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Users;

/// <summary>Invitations (invite, resend, revoke) and sending a verification email for another user. Links and tokens never appear in responses or the audit log.</summary>
internal static class UserInvitationEndpoints
{
    internal const string AlreadyAccepted = "This user has already accepted the invitation.";
    internal const string AlreadyConfirmed = "Your email is already confirmed.";
    internal const string TooManyVerifications = "Too many verification emails. Try again in a few minutes.";
    internal const string NoRolesWithoutAccess = "Roles cannot be given here because the Access module is not installed.";
    internal const string UnknownRoles = "One or more roles do not exist.";

    internal static async Task<IResult> InviteAsync(
        InviteUserRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        RoleManager<AdminRole> roleManager,
        IValidator<UserInput> validator,
        IAdminAccountEmails emails,
        IServiceProvider services,
        IAdminAuditContext audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ValidationResult validation = await validator.ValidateAsync(new UserInput(null, request.Email, request.DisplayName), cancellationToken).ConfigureAwait(false);
        Dictionary<string, string[]> errors = ValidationMapping.ToErrors(validation);

        string email = request.Email?.Trim() ?? string.Empty;
        audit.Target("user", null, email.Length == 0 ? null : email);

        var roles = new List<AdminRole>();
        Guid[] roleIds = request.RoleIds?.Distinct().ToArray() ?? [];
        IAdminRoleAssignmentPolicy? policy = services.GetService<IAdminRoleAssignmentPolicy>();
        if (roleIds.Length > 0)
        {
            if (policy is null)
            {
                errors["roleIds"] = [NoRolesWithoutAccess];
            }
            else
            {
                foreach (Guid roleId in roleIds)
                {
                    if (await roleManager.FindByIdAsync(roleId.ToString()).ConfigureAwait(false) is { } role)
                    {
                        roles.Add(role);
                    }
                    else
                    {
                        errors["roleIds"] = [UnknownRoles];
                        break;
                    }
                }
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // access.roles.assign and rule R4, as the Access module defines them.
        if (roles.Count > 0 && await policy!.CheckAssignAsync(principal, roles, cancellationToken).ConfigureAwait(false) is { } notAllowed)
        {
            return notAllowed;
        }

        var user = new AdminUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = false,
            DisplayName = request.DisplayName!.Trim(),
            CreatedAt = time.GetUtcNow(),
            InvitedAt = time.GetUtcNow(),
            LockoutEnabled = true,
        };

        IdentityResult created = await users.CreateAsync(user).ConfigureAwait(false); // no password until the invitation is accepted
        if (!created.Succeeded)
        {
            return Results.ValidationProblem(ValidationMapping.ToErrors(created.Errors, "email"));
        }

        if (roles.Count > 0)
        {
            IdentityResult added = await users.AddToRolesAsync(user, roles.Select(r => r.Name!)).ConfigureAwait(false);
            if (!added.Succeeded)
            {
                await users.DeleteAsync(user).ConfigureAwait(false);
                return UsersModule.Failed(added);
            }
        }

        audit.Target("user", user.Id.ToString(), email);
        audit.Change("email", null, email);
        audit.Change("displayName", null, user.DisplayName);
        if (roles.Count > 0)
        {
            audit.Change("rolesAdded", null, roles.Select(r => r.Name!).Order(StringComparer.Ordinal).ToArray());
        }

        await emails.SendInvitationAsync(user, await InviterNameAsync(principal, users).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return Results.Created($"/api/admin/users/{user.Id}", UserMapping.ToResponse(user, roles.Select(r => r.Name!).Order(StringComparer.Ordinal).ToList(), time.GetUtcNow()));
    }

    internal static async Task<IResult> ResendAsync(
        Guid id,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions,
        IAdminAccountEmails emails,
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

        if (!UserMapping.IsInvited(user))
        {
            return UsersModule.RuleViolation(AlreadyAccepted);
        }

        // A new security stamp makes every earlier link useless.
        IdentityResult stamp = await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        if (!stamp.Succeeded)
        {
            return UsersModule.Failed(stamp);
        }

        await emails.SendInvitationAsync(user, await InviterNameAsync(principal, users).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }

    internal static async Task<IResult> RevokeAsync(
        Guid id,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions,
        IAdminAuditContext audit,
        ProfileFieldStore profile,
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

        if (!UserMapping.IsInvited(user))
        {
            return UsersModule.RuleViolation(AlreadyAccepted);
        }

        IdentityResult result = await users.DeleteAsync(user).ConfigureAwait(false);
        if (result.Succeeded)
        {
            await profile.DeleteForUserAsync(user.Id, cancellationToken).ConfigureAwait(false);
        }

        return result.Succeeded ? Results.NoContent() : UsersModule.Failed(result);
    }

    internal static async Task<IResult> SendVerificationAsync(
        Guid id,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions,
        IAdminAccountEmails emails,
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

        if (user.EmailConfirmed)
        {
            return UsersModule.RuleViolation(AlreadyConfirmed);
        }

        if (!emails.TryAcquireVerification(user))
        {
            return Results.Problem(detail: TooManyVerifications, statusCode: StatusCodes.Status429TooManyRequests, title: "Too many requests");
        }

        await emails.SendVerificationAsync(user, cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// After an administrator changed a user's email address: asks the new address to confirm. A user who has not accepted their invitation
    /// gets a fresh invitation instead (the old link, sent to the old address, stops working), because confirming an address would not help them.
    /// </summary>
    internal static async Task SendToNewAddressAsync(ClaimsPrincipal principal, AdminUser user, UserManager<AdminUser> users, IAdminAccountEmails emails)
    {
        if (UserMapping.IsInvited(user))
        {
            if ((await users.UpdateSecurityStampAsync(user).ConfigureAwait(false)).Succeeded)
            {
                await emails.SendInvitationAsync(user, await InviterNameAsync(principal, users).ConfigureAwait(false)).ConfigureAwait(false);
            }

            return;
        }

        await emails.SendVerificationAsync(user).ConfigureAwait(false);
    }

    private static async Task<string> InviterNameAsync(ClaimsPrincipal principal, UserManager<AdminUser> users)
    {
        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        return caller?.DisplayName ?? caller?.Email ?? "An administrator";
    }
}
