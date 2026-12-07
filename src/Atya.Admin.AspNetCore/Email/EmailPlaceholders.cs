using System.Text.RegularExpressions;

namespace Atya.Admin.Email;

/// <summary>
/// The <c>{{name}}</c> placeholder syntax of email templates. A name starts with a letter and holds letters and digits (for example <c>link</c> or <c>expiresAt</c>).
/// </summary>
public static partial class EmailPlaceholders
{
    /// <summary>The automatic placeholder holding the product name (setting <c>email.branding.product-name</c>).</summary>
    public const string ProductName = "productName";

    /// <summary>The automatic placeholder holding the recipient's display name (their address when no name is known).</summary>
    public const string RecipientName = "recipientName";

    /// <summary>Gets the placeholders every template can use without declaring them.</summary>
    public static IReadOnlyList<string> Automatic { get; } = [ProductName, RecipientName];

    /// <summary>Finds the distinct placeholder names used in <paramref name="text"/>.</summary>
    /// <param name="text">A subject or body.</param>
    /// <returns>The names without braces, in order of first use.</returns>
    public static IReadOnlyList<string> Find(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        return Pattern().Matches(text).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Replaces every placeholder in one pass (a value is never scanned for placeholders again).</summary>
    /// <param name="text">A subject or body.</param>
    /// <param name="valueOf">Returns the text for a placeholder name.</param>
    /// <returns>The rendered text.</returns>
    public static string Render(string text, Func<string, string> valueOf)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(valueOf);
        return Pattern().Replace(text, match => valueOf(match.Groups[1].Value));
    }

    [GeneratedRegex(@"\{\{([A-Za-z][A-Za-z0-9]*)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
