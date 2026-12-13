using System.Text.Json;

namespace ParentalControl.Core.Data;

// The update the service has downloaded and verified, waiting for an admin to install it.
// Written by the service, read by the Admin UI (both can access ProgramData\ParentalControl).
public static class UpdateInfoFile
{
    public static string Directory => Path.Combine(Path.GetDirectoryName(DatabaseManager.DatabasePath)!, "update");
    private static string FilePath => Path.Combine(Directory, "available.json");

    public static string? ReadyVersion()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            using var json = JsonDocument.Parse(File.ReadAllText(FilePath));
            return json.RootElement.TryGetProperty("Version", out var v) ? v.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    public static void Save(string version)
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new { Version = version }));
    }

    public static void Clear()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch { }
    }
}
