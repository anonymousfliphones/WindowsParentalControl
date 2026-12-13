using System.Security.Cryptography;
using System.Text;
using ParentalControl.Core.Data;

namespace ParentalControl.Core.Security;

/// <summary>
/// The master code, a recovery code accepted wherever the admin password is. It exists only on PCs that
/// were installed with an installer built with a master code: that installer writes the code's salted
/// PBKDF2-SHA256 hash to C:\ProgramData\ParentalControl\master.hash (SYSTEM and Administrators only).
/// GitHub releases carry no master code and leave an existing master.hash alone, so updating keeps it
/// and a fresh install from GitHub has none.
/// </summary>
public static class MasterCode
{
    private static readonly string HashFile =
        Path.Combine(Path.GetDirectoryName(DatabaseManager.DatabasePath)!, "master.hash");

    public static bool IsSet => ReadHash() is not null;

    public static bool Matches(string input)
    {
        var stored = ReadHash();
        if (stored is null || string.IsNullOrEmpty(input)) return false;

        // Format: pbkdf2-sha256$iterations$saltBase64$hashBase64
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out var iterations)) return false;

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(input), salt, iterations,
                HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string? ReadHash()
    {
        try
        {
            if (!File.Exists(HashFile)) return null;
            var text = File.ReadAllText(HashFile).Trim();
            return text.Length == 0 ? null : text;
        }
        catch
        {
            return null;
        }
    }
}
