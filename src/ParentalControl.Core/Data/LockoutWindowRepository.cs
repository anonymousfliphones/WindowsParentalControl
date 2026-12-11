using Microsoft.Data.Sqlite;
using ParentalControl.Core.Models;

namespace ParentalControl.Core.Data;

public static class LockoutWindowRepository
{
    public static List<LockoutWindow> GetByUserId(int userId)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, user_id, window_start, window_end, label FROM lockout_windows WHERE user_id = @userId ORDER BY window_start";
        cmd.Parameters.AddWithValue("@userId", userId);

        var list = new List<LockoutWindow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new LockoutWindow
            {
                Id = reader.GetInt32(0),
                UserId = reader.GetInt32(1),
                WindowStart = TimeOnly.Parse(reader.GetString(2)),
                WindowEnd = TimeOnly.Parse(reader.GetString(3)),
                Label = reader.GetString(4)
            });
        }
        return list;
    }

    public static void Add(LockoutWindow window)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO lockout_windows (user_id, window_start, window_end, label) VALUES (@userId, @start, @end, @label)";
        cmd.Parameters.AddWithValue("@userId", window.UserId);
        cmd.Parameters.AddWithValue("@start", window.WindowStart.ToString("HH:mm"));
        cmd.Parameters.AddWithValue("@end", window.WindowEnd.ToString("HH:mm"));
        cmd.Parameters.AddWithValue("@label", window.Label);
        cmd.ExecuteNonQuery();
    }

    public static void Delete(int windowId)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM lockout_windows WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", windowId);
        cmd.ExecuteNonQuery();
    }

    public static void DeleteAllForUser(int userId)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM lockout_windows WHERE user_id = @userId";
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.ExecuteNonQuery();
    }
}
