using System.Security.Cryptography;
using System.Text;

namespace ParentalControl.Core.Security;

/// <summary>
/// The baked-in master code. Only a salted PBKDF2-SHA256 hash is compiled in, so the code can't be
/// read out of the program files. build.ps1 writes the hash into MasterCode.Generated.local.cs
/// (gitignored) from installer\master-code.local or the PC_MASTER_CODE_HASH environment variable.
/// Without that file there is no master code.
/// </summary>
public static partial class MasterCode
{
    // Format: pbkdf2-sha256$iterations$saltBase64$hashBase64
    static partial void GetHash(ref string? hash);

    public static bool IsSet
    {
        get
        {
            string? h = null;
            GetHash(ref h);
            return !string.IsNullOrEmpty(h);
        }
    }

    public static bool Matches(string input)
    {
        string? stored = null;
        GetHash(ref stored);
        if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(input)) return false;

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
}
