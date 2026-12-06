using System.Net.Mail;
using Atya.Admin.Identity;
using Atya.Data.Pagination;
using Atya.Errors.Validation.Abstractions;
using Atya.Errors.Validation.Extensions;
using Atya.Errors.Validation.Models;
using Atya.Foundation.Results;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Users;

/// <summary>Validates email and display name for create and update.</summary>
internal sealed class UserInputValidator(UserManager<AdminUser> users) : IValidator<UserInput>
{
    public const int MaxEmailLength = 256;
    public const int MaxDisplayNameLength = 100;
    public const string EmailInUse = "This email is already in use.";

    public async ValueTask<ValidationResult> ValidateAsync(UserInput instance, CancellationToken cancellationToken = default)
    {
        var failures = new List<ValidationFailure>();

        string email = instance.Email?.Trim() ?? string.Empty;
        if (email.Length == 0)
        {
            failures.Add(ValidationFailure.Create("email", "Enter an email address.", "validation.required"));
        }
        else if (email.Length > MaxEmailLength)
        {
            failures.Add(ValidationFailure.Create("email", $"Email must be at most {MaxEmailLength} characters.", "validation.out_of_range"));
        }
        else if (!IsValidEmail(email))
        {
            failures.Add(ValidationFailure.Create("email", "Enter a valid email address.", "validation.invalid"));
        }
        else
        {
            AdminUser? existing = await users.FindByEmailAsync(email).ConfigureAwait(false);
            if (existing is not null && existing.Id != instance.ExistingId)
            {
                failures.Add(ValidationFailure.Create("email", EmailInUse, "validation.duplicate"));
            }
        }

        string displayName = instance.DisplayName?.Trim() ?? string.Empty;
        if (displayName.Length == 0)
        {
            failures.Add(ValidationFailure.Create("displayName", "Enter a display name.", "validation.required"));
        }
        else if (displayName.Length > MaxDisplayNameLength)
        {
            failures.Add(ValidationFailure.Create("displayName", $"Display name must be at most {MaxDisplayNameLength} characters.", "validation.out_of_range"));
        }

        return ValidationResult.FromFailures(failures);
    }

    private static bool IsValidEmail(string email) =>
        MailAddress.TryCreate(email, out MailAddress? parsed) && string.Equals(parsed.Address, email, StringComparison.Ordinal);
}

/// <summary>Validates the list query: paging through <see cref="PageRequest"/>, sort and direction.</summary>
internal sealed class ListUsersQueryValidator : IValidator<ListUsersQuery>
{
    public const int MaxPageSize = 100;
    public const int MaxRoleLength = 256;

    public ValueTask<ValidationResult> ValidateAsync(ListUsersQuery instance, CancellationToken cancellationToken = default)
    {
        var failures = new List<ValidationFailure>();

        Result<PageRequest> page = PageRequest.Create(instance.Page, instance.PageSize);
        if (page.IsFailure)
        {
            string field = instance.Page <= 0 ? "page" : "pageSize";
            failures.Add(ValidationFailure.Create(field, page.Error.Message, "validation.invalid"));
        }
        else if (instance.PageSize > MaxPageSize)
        {
            failures.Add(ValidationFailure.Create("pageSize", $"Page size must be at most {MaxPageSize}.", "validation.out_of_range"));
        }

        if (instance.Sort is not null && !UserSort.IsKnown(instance.Sort))
        {
            failures.Add(ValidationFailure.Create("sort", "Sort must be email, displayName, createdAt or lastSignInAt.", "validation.invalid"));
        }

        if (instance.Dir is not null && !string.Equals(instance.Dir, "asc", StringComparison.OrdinalIgnoreCase) && !string.Equals(instance.Dir, "desc", StringComparison.OrdinalIgnoreCase))
        {
            failures.Add(ValidationFailure.Create("dir", "Dir must be asc or desc.", "validation.invalid"));
        }

        if (instance.Role is not null && instance.Role.Length > MaxRoleLength)
        {
            failures.Add(ValidationFailure.Create("role", $"Role must be at most {MaxRoleLength} characters.", "validation.out_of_range"));
        }

        return ValueTask.FromResult(ValidationResult.FromFailures(failures));
    }
}

internal static class UserSort
{
    public static bool IsKnown(string sort) =>
        string.Equals(sort, "email", StringComparison.OrdinalIgnoreCase)
        || string.Equals(sort, "displayName", StringComparison.OrdinalIgnoreCase)
        || string.Equals(sort, "createdAt", StringComparison.OrdinalIgnoreCase)
        || string.Equals(sort, "lastSignInAt", StringComparison.OrdinalIgnoreCase);
}

internal static class ValidationMapping
{
    /// <summary>Groups failures by camelCase field name for <c>Results.ValidationProblem</c>.</summary>
    public static Dictionary<string, string[]> ToErrors(ValidationResult result) =>
        result.Errors
            .GroupBy(f => f.PropertyName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.Message).ToArray(), StringComparer.Ordinal);

    /// <summary>Maps Identity errors to fields: password rules under <paramref name="passwordField"/>, email problems under <c>email</c>.</summary>
    public static Dictionary<string, string[]> ToErrors(IEnumerable<IdentityError> identityErrors, string passwordField) =>
        identityErrors
            .GroupBy(e => FieldOf(e.Code, passwordField), StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.Code is "DuplicateEmail" or "DuplicateUserName" ? UserInputValidator.EmailInUse : e.Description).Distinct(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

    private static string FieldOf(string code, string passwordField) =>
        code.StartsWith("Password", StringComparison.Ordinal) ? passwordField
        : code is "DuplicateEmail" or "DuplicateUserName" or "InvalidEmail" or "InvalidUserName" ? "email"
        : passwordField;
}
