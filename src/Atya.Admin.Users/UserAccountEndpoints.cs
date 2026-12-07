using System.Security.Claims;
using System.Text.RegularExpressions;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Users;

/// <summary>Every <c>AspNetUsers</c> column as shown by <c>GET /api/admin/users/{id}/account</c>. Never includes the password hash or security stamp.</summary>
public sealed record UserAccount(
    Guid Id,
    string DisplayName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSignInAt,
    string UserName,
    string NormalizedUserName,
    string Email,
    string NormalizedEmail,
    bool EmailConfirmed,
    string? PhoneNumber,
    bool PhoneNumberConfirmed,
    bool TwoFactorEnabled,
    bool LockoutEnabled,
    DateTimeOffset? LockoutEnd,
    int AccessFailedCount,
    bool HasPassword,
    bool IsDisabled,
    string ConcurrencyStamp);

/// <summary>Body of <c>PUT /api/admin/users/{id}/account</c>.</summary>
public sealed record UpdateAccountRequest(
    string? ConcurrencyStamp,
    bool EmailConfirmed,
    string? PhoneNumber,
    bool PhoneNumberConfirmed,
    bool TwoFactorEnabled,
    bool LockoutEnabled,
    DateTimeOffset? LockoutEnd,
    int AccessFailedCount);

internal static partial class UserAccountEndpoints
{
    internal const int MaxPhoneLength = 32;
    internal const string Conflict = "Someone else changed this user. Reload and try again.";
    internal const string TwoFactorOnlyByUser = "Two-factor sign-in can only be turned on by the user.";
    internal const string UseDisable = "Use Disable to lock an account permanently.";
    internal const string CannotLockSelf = "You cannot lock your own account.";

    internal static UserAccount ToAccount(AdminUser user) =>
        new(
            user.Id,
            user.DisplayName ?? user.Email ?? string.Empty,
            user.CreatedAt,
            user.LastSignInAt,
            user.UserName ?? string.Empty,
            user.NormalizedUserName ?? string.Empty,
            user.Email ?? string.Empty,
            user.NormalizedEmail ?? string.Empty,
            user.EmailConfirmed,
            user.PhoneNumber,
            user.PhoneNumberConfirmed,
            user.TwoFactorEnabled,
            user.LockoutEnabled,
            user.LockoutEnd,
            user.AccessFailedCount,
            user.PasswordHash is not null,
            UserMapping.IsDisabled(user),
            user.ConcurrencyStamp ?? string.Empty);

    internal static async Task<IResult> GetAsync(Guid id, UserManager<AdminUser> users)
    {
        AdminUser? user = await users.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        return user is null ? UsersModule.UserNotFound() : Results.Ok(ToAccount(user));
    }

    internal static async Task<IResult> UpdateAsync(
        Guid id,
        UpdateAccountRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminPermissionService permissions,
        IOptions<IdentityOptions> identityOptions,
        IAdminAccountEmails emails,
        IAdminAuditContext audit,
        TimeProvider time)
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

        if (!string.Equals(request.ConcurrencyStamp, user.ConcurrencyStamp, StringComparison.Ordinal))
        {
            return ConflictResult();
        }

        int maxFailed = identityOptions.Value.Lockout.MaxFailedAccessAttempts;
        string? phone = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        bool disabled = UserMapping.IsDisabled(user);
        DateTimeOffset? requestedEnd = request.LockoutEnd?.ToUniversalTime(); // Npgsql only stores UTC offsets.
        DateTimeOffset now = time.GetUtcNow();

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (phone is not null && phone.Length > MaxPhoneLength)
        {
            errors["phoneNumber"] = [$"Phone number must be at most {MaxPhoneLength} characters."];
        }
        else if (phone is not null && !PhonePattern().IsMatch(phone))
        {
            errors["phoneNumber"] = ["Use only digits, spaces and + - ( )."];
        }

        if (request.TwoFactorEnabled && !user.TwoFactorEnabled)
        {
            errors["twoFactorEnabled"] = [TwoFactorOnlyByUser];
        }

        if (request.AccessFailedCount < 0 || request.AccessFailedCount > maxFailed)
        {
            errors["accessFailedCount"] = [$"Enter a number from 0 to {maxFailed}."];
        }

        if (disabled ? !IsPermanent(requestedEnd) : IsPermanent(requestedEnd))
        {
            errors["lockoutEnd"] = [UseDisable];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // Only a lockout that is new or changed counts as "setting" one.
        bool setsFutureLockout = !disabled && requestedEnd is { } end && end > now && !SameInstant(end, user.LockoutEnd);
        if (setsFutureLockout)
        {
            if (string.Equals(users.GetUserId(principal), id.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return UsersModule.RuleViolation(CannotLockSelf);
            }

            if (await UsersModule.IsLastEnabledSuperAdminAsync(users, user).ConfigureAwait(false))
            {
                return UsersModule.RuleViolation(UsersModule.LastSuperAdmin);
            }
        }

        bool turnsTwoFactorOff = user.TwoFactorEnabled && !request.TwoFactorEnabled;
        UserAccount before = ToAccount(user);

        user.EmailConfirmed = request.EmailConfirmed;
        user.PhoneNumber = phone;
        user.PhoneNumberConfirmed = request.PhoneNumberConfirmed;
        user.LockoutEnabled = request.LockoutEnabled;
        user.AccessFailedCount = request.AccessFailedCount;
        if (!disabled)
        {
            user.LockoutEnd = requestedEnd;
        }

        IdentityResult result = await users.UpdateAsync(user).ConfigureAwait(false);
        if (result.Succeeded && turnsTwoFactorOff)
        {
            // Both of these update the security stamp, which ends the user's sessions.
            result = await users.SetTwoFactorEnabledAsync(user, false).ConfigureAwait(false);
            if (result.Succeeded)
            {
                result = await users.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
            }
        }
        else if (result.Succeeded && setsFutureLockout)
        {
            result = await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        }

        if (result.Succeeded)
        {
            UserAccount after = ToAccount(user);
            RecordChange(audit, "emailConfirmed", before.EmailConfirmed, after.EmailConfirmed);
            RecordChange(audit, "phoneNumber", before.PhoneNumber, after.PhoneNumber);
            RecordChange(audit, "phoneNumberConfirmed", before.PhoneNumberConfirmed, after.PhoneNumberConfirmed);
            RecordChange(audit, "twoFactorEnabled", before.TwoFactorEnabled, after.TwoFactorEnabled);
            RecordChange(audit, "lockoutEnabled", before.LockoutEnabled, after.LockoutEnabled);
            RecordChange(audit, "lockoutEnd", before.LockoutEnd, after.LockoutEnd);
            RecordChange(audit, "accessFailedCount", before.AccessFailedCount, after.AccessFailedCount);
            if (turnsTwoFactorOff)
            {
                await emails.SendTwoFactorChangedAlertAsync(user, enabled: false).ConfigureAwait(false);
            }

            return Results.Ok(after);
        }

        return result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
            ? ConflictResult()
            : UsersModule.Failed(result);
    }

    private static void RecordChange<T>(IAdminAuditContext audit, string field, T oldValue, T newValue)
    {
        if (!EqualityComparer<T>.Default.Equals(oldValue, newValue))
        {
            audit.Change(field, oldValue, newValue);
        }
    }

    // The database keeps microseconds, so a value the client got back from us can differ by a few ticks.
    private static bool SameInstant(DateTimeOffset a, DateTimeOffset? b) => b is { } other && Math.Abs((a - other).TotalMilliseconds) < 1;

    private static bool IsPermanent(DateTimeOffset? lockoutEnd) => lockoutEnd is { } end && end.UtcDateTime.Year >= 9999;

    private static IResult ConflictResult() =>
        Results.Problem(detail: Conflict, statusCode: StatusCodes.Status409Conflict, title: "Conflict");

    [GeneratedRegex(@"^[0-9 +\-()]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PhonePattern();
}
