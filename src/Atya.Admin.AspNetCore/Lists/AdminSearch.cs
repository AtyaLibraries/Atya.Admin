namespace Atya.Admin;

/// <summary>Helpers for text search with PostgreSQL <c>ILIKE</c>.</summary>
public static class AdminSearch
{
    /// <summary>The escape character of the patterns; pass it to <c>EF.Functions.ILike</c>.</summary>
    public const string EscapeCharacter = "\\";

    /// <summary>Escapes <c>\</c>, <c>%</c> and <c>_</c>, so the text matches itself and not as a pattern.</summary>
    /// <param name="text">The text a user typed.</param>
    /// <returns>The escaped text.</returns>
    public static string EscapeLike(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
    }

    /// <summary>The pattern that finds the trimmed text anywhere: <c>%text%</c>, escaped.</summary>
    /// <param name="text">The text a user typed.</param>
    /// <returns>The pattern.</returns>
    public static string ContainsPattern(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return "%" + EscapeLike(text.Trim()) + "%";
    }
}
