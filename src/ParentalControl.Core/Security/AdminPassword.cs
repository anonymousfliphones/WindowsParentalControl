using System.Security.Cryptography;
using System.Text;

namespace ParentalControl.Core.Security;

public static class AdminPassword
{
    private static readonly string HashFile =
        Path.Combine(@"C:\ProgramData\ParentalControl", "admin.hash");

    public static bool IsSet() => File.Exists(HashFile);

    public static void Set(string password)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(HashFile)!);
        File.WriteAllText(HashFile, Hash(password));
    }

    // Accepts the stored admin password or the baked-in master code.
    public static bool Verify(string input)
    {
        if (MasterCode.Value is not null && input == MasterCode.Value)
            return true;
        if (!IsSet()) return false;
        return File.ReadAllText(HashFile).Trim() == Hash(input);
    }

    private static string Hash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
