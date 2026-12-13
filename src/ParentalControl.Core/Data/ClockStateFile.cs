using System.Text.Json;

namespace ParentalControl.Core.Data;

// The service's clock state, kept next to the database (SYSTEM and Administrators only).
public sealed class ClockState
{
    // The saved time zone (TimeZoneInfo.ToSerializedString). Limits use it, not the PC's current zone.
    public string? Zone { get; set; }

    // The service's own idea of today's date (yyyy-MM-dd), so the Admin UI edits the same day.
    public string? Today { get; set; }

    // The last time the service trusted (UTC), saved about once a minute. After a restart the
    // service clock never starts earlier than this, even offline.
    public DateTime? LastTrustedUtc { get; set; }

    // User SID -> day (yyyy-MM-dd) on which a clock or time zone change was caught.
    public Dictionary<string, string> TamperedDays { get; set; } = new();
}

public static class ClockStateFile
{
    private static readonly string FilePath = Path.Combine(Path.GetDirectoryName(DatabaseManager.DatabasePath)!, "clock.json");

    public static ClockState Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<ClockState>(File.ReadAllText(FilePath)) ?? new ClockState();
        }
        catch { }
        return new ClockState();
    }

    public static void Save(ClockState state)
    {
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state));
        File.Move(temp, FilePath, overwrite: true);
    }

    // Today as the service sees it; falls back to the PC clock if the service hasn't written it yet.
    public static DateOnly Today() =>
        DateOnly.TryParseExact(Load().Today, "yyyy-MM-dd", out var day) ? day : DateOnly.FromDateTime(DateTime.Now);
}
