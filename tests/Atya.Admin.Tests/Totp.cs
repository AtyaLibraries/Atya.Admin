using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace Atya.Admin.Tests;

/// <summary>
/// RFC 6238 time-based one-time passwords (HMAC-SHA1, 30-second steps, 6 digits), as authenticator apps compute them.
/// Lets tests produce the code an app would show for a shared key.
/// </summary>
internal static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>The code for <paramref name="sharedKey"/> (base32; spaces and case are ignored) at <paramref name="at"/>.</summary>
    public static string Code(string sharedKey, DateTimeOffset at)
    {
        byte[] key = DecodeBase32(sharedKey.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant());
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, at.ToUnixTimeSeconds() / 30);

#pragma warning disable CA5350 // RFC 6238 authenticator apps use HMAC-SHA1; this is the test-side counterpart of the server check.
        byte[] hash = HMACSHA1.HashData(key, counter);
#pragma warning restore CA5350

        int offset = hash[^1] & 0x0F;
        int binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>The code for right now.</summary>
    public static string Now(string sharedKey) => Code(sharedKey, DateTimeOffset.UtcNow);

    /// <summary>A six-digit code that is wrong for <paramref name="sharedKey"/> in every window the server accepts.</summary>
    public static string Wrong(string sharedKey)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        HashSet<string> valid = Enumerable.Range(-3, 7).Select(step => Code(sharedKey, now.AddSeconds(step * 30))).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(0, 1_000_000).Select(n => n.ToString("D6", CultureInfo.InvariantCulture)).First(code => !valid.Contains(code));
    }

    private static byte[] DecodeBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0;
        int bits = 0;
        foreach (char c in text)
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(c, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)((buffer >> bits) & 0xFF));
            }
        }

        return [.. bytes];
    }
}
