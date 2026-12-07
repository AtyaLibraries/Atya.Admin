using System.Reflection;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Identity;

/// <summary>
/// Extra password rules on top of the length rule: no very common passwords, and nothing that contains the user's name or email.
/// </summary>
/// <remarks>
/// The common-password list is the top 1,000 entries of SecLists
/// <c>Passwords/Common-Credentials/10k-most-common.txt</c> (https://github.com/danielmiessler/SecLists, MIT licence,
/// Copyright (c) 2018 Daniel Miessler), lower-cased, embedded as <c>common-passwords.txt</c>.
/// </remarks>
internal sealed class AdminPasswordValidator : IPasswordValidator<AdminUser>
{
    public const string CommonPasswordCode = "CommonPassword";
    public const string PersonalInfoCode = "PasswordContainsPersonalInfo";
    public const string CommonPasswordMessage = "This password is too common. Choose a less predictable one.";
    public const string PersonalInfoMessage = "The password must not contain your name or email.";

    private const int MinimumPersonalPartLength = 4;

    private static readonly Lazy<HashSet<string>> CommonPasswords = new(LoadCommonPasswords);

    public Task<IdentityResult> ValidateAsync(UserManager<AdminUser> manager, AdminUser user, string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return Task.FromResult(IdentityResult.Success); // emptiness is reported by the length rule and the request validators
        }

        var errors = new List<IdentityError>();
        if (CommonPasswords.Value.Contains(password.ToLowerInvariant()))
        {
            errors.Add(new IdentityError { Code = CommonPasswordCode, Description = CommonPasswordMessage });
        }

        if (ContainsPersonalInfo(user, password))
        {
            errors.Add(new IdentityError { Code = PersonalInfoCode, Description = PersonalInfoMessage });
        }

        return Task.FromResult(errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed([.. errors]));
    }

    private static bool ContainsPersonalInfo(AdminUser user, string password)
    {
        string? localPart = user.Email?.Split('@')[0].Trim();
        string? displayName = user.DisplayName?.Trim();
        return Contains(password, localPart) || Contains(password, displayName);
    }

    private static bool Contains(string password, string? part) =>
        part is { Length: >= MinimumPersonalPartLength } && password.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> LoadCommonPasswords()
    {
        using Stream stream = typeof(AdminPasswordValidator).Assembly.GetManifestResourceStream("common-passwords.txt")
            ?? throw new InvalidOperationException("The embedded common-passwords.txt resource is missing.");
        using var reader = new StreamReader(stream);
        var set = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            string entry = line.Trim().ToLowerInvariant();
            if (entry.Length > 0)
            {
                set.Add(entry);
            }
        }

        return set;
    }
}
