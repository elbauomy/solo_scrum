using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;

namespace SoloScrum.Domain.Security;

/// <summary>
/// Password hashing, compatible with the previous version: "scrypt$16384$8$1$&lt;salt&gt;$&lt;hash&gt;" (base64),
/// so every existing password keeps working.
/// </summary>
public static class Passwords
{
    private const int N = 16384, R = 8, P = 1, KeyLength = 32;

    /// <summary>Checked when the user does not exist, so a wrong user name takes as long as a wrong password.</summary>
    private const string DummyHash = "scrypt$16384$8$1$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = SCrypt.Generate(Encoding.UTF8.GetBytes(password), salt, N, R, P, KeyLength);
        return string.Join('$', "scrypt", N, R, P, Convert.ToBase64String(salt), Convert.ToBase64String(key));
    }

    public static bool Verify(string password, string? stored)
    {
        var parts = (string.IsNullOrEmpty(stored) ? DummyHash : stored).Split('$');
        if (parts.Length != 6 || parts[0] != "scrypt") return false;
        try
        {
            var expected = Convert.FromBase64String(parts[5]);
            var key = SCrypt.Generate(Encoding.UTF8.GetBytes(password), Convert.FromBase64String(parts[4]),
                int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]), expected.Length);
            return !string.IsNullOrEmpty(stored) && CryptographicOperations.FixedTimeEquals(key, expected);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// A temporary password an administrator can hand over: at least 14 characters (more when the minimum is higher),
    /// always with letters and numbers, no look-alike characters.
    /// </summary>
    public static string GenerateTemporary(int minLength = 8)
    {
        const string letters = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ";
        const string digits = "23456789";
        const string all = letters + digits;
        var length = Math.Max(14, minLength);
        while (true)
        {
            var chars = new char[length];
            for (var i = 0; i < length; i++) chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
            var s = new string(chars);
            if (s.Any(char.IsLetter) && s.Any(char.IsDigit)) return s;
        }
    }
}

/// <summary>User name helpers and the two accounts from the environment, which become the first users.</summary>
public static class Credentials
{
    /// <summary>"  Khaled   ElBauomy " and "khaled elbauomy" are the same user name.</summary>
    public static string NormalizeName(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>"khaled elbauomy" → "Khaled Elbauomy"</summary>
    public static string DisplayName(string s) =>
        string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    public sealed record Account(string Username, string Role, string? Password);

    /// <summary>The owner (Administrator) and the viewer, with passwords from APP_PASSWORD and VIEWER_PASSWORD.</summary>
    public static IReadOnlyList<Account> FromEnvironment(Func<string, string?> env) =>
    [
        new(NonEmpty(env("ADMIN_USERNAME")) ?? "khaled elbauomy", "admin", env("APP_PASSWORD")),
        new(NonEmpty(env("VIEWER_USERNAME")) ?? "remoon milad", "viewer", env("VIEWER_PASSWORD")),
    ];

    private static string? NonEmpty(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
