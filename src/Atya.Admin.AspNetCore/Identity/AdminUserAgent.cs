namespace Atya.Admin.Identity;

/// <summary>Turns a user agent into words.</summary>
internal static class AdminUserAgent
{
    /// <summary>A short, readable "Chrome on Windows" from a user agent; never the raw header.</summary>
    public static string Describe(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "an unknown browser";
        }

        string browser =
            Has(userAgent, "Edg/") || Has(userAgent, "Edge/") ? "Edge"
            : Has(userAgent, "OPR/") || Has(userAgent, "Opera") ? "Opera"
            : Has(userAgent, "Firefox/") ? "Firefox"
            : Has(userAgent, "Chrome/") || Has(userAgent, "CriOS/") ? "Chrome"
            : Has(userAgent, "Safari/") ? "Safari"
            : "an unknown browser";
        string? system =
            Has(userAgent, "Windows") ? "Windows"
            : Has(userAgent, "Android") ? "Android"
            : Has(userAgent, "iPhone") || Has(userAgent, "iPad") ? "iOS"
            : Has(userAgent, "Mac OS X") || Has(userAgent, "Macintosh") ? "macOS"
            : Has(userAgent, "Linux") ? "Linux"
            : null;
        return system is null ? browser : $"{browser} on {system}";
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
