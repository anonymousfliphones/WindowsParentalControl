namespace ParentalControl.Core.Models;

public sealed class LimitConfig
{
    public int UserId { get; set; }
    public int DailyMinutes { get; set; }
}
