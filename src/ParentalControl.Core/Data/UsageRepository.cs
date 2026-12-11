namespace ParentalControl.Core.Data;

// Only today's minute count per user is kept; older rows are deleted at each day rollover.
public static class UsageRepository
{
    public static int GetMinutes(int userId, DateOnly date)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT minutes_used FROM usage WHERE user_id = @userId AND date = @date";
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd"));
        return cmd.ExecuteScalar() is long minutes ? (int)minutes : 0;
    }

    public static void AddMinutes(int userId, DateOnly date, int minutes)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO usage (user_id, date, minutes_used) VALUES (@userId, @date, @minutes)
            ON CONFLICT(user_id, date) DO UPDATE SET minutes_used = minutes_used + excluded.minutes_used
            """;
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("@minutes", minutes);
        cmd.ExecuteNonQuery();
    }

    public static void SetMinutes(int userId, DateOnly date, int minutes)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO usage (user_id, date, minutes_used) VALUES (@userId, @date, @minutes)
            ON CONFLICT(user_id, date) DO UPDATE SET minutes_used = excluded.minutes_used
            """;
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("@minutes", minutes);
        cmd.ExecuteNonQuery();
    }

    public static void DeleteBefore(DateOnly date)
    {
        using var conn = DatabaseManager.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM usage WHERE date < @date";
        cmd.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd"));
        cmd.ExecuteNonQuery();
    }
}
