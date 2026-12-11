namespace ParentalControl.Core.Models;

public sealed class LockoutWindow
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public TimeOnly WindowStart { get; set; }
    public TimeOnly WindowEnd { get; set; }
    public string Label { get; set; } = "";

    public string DisplayText =>
        $"{WindowStart:h:mm tt} – {WindowEnd:h:mm tt}";

    // Overnight windows (end before start, e.g. 10 PM – 7 AM) wrap past midnight.
    public bool Contains(TimeOnly time)
    {
        if (WindowStart <= WindowEnd)
            return time >= WindowStart && time < WindowEnd;
        return time >= WindowStart || time < WindowEnd;
    }
}
