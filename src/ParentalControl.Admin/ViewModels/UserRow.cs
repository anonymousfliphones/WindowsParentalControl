using CommunityToolkit.Mvvm.ComponentModel;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;

namespace ParentalControl.Admin.ViewModels;

public partial class UserRow : ObservableObject
{
    [ObservableProperty] private int _id;
    [ObservableProperty] private string _sid = string.Empty;
    [ObservableProperty] private string _username = string.Empty;
    [ObservableProperty] private bool _isRestricted;
    [ObservableProperty] private bool _isAdmin;

    public string UserType => IsAdmin ? "Administrator" : "Standard User";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockoutSummary))]
    private int _windowCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LimitSummary))]
    private int? _dailyMinutes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LimitSummary))]
    private int _todayMinutesUsed;

    public string LockoutSummary => WindowCount switch
    {
        0 => "No lockout",
        1 => "1 lockout window",
        _ => $"{WindowCount} lockout windows"
    };

    public string LimitSummary
    {
        get
        {
            if (DailyMinutes is not int total) return "No daily limit";
            var remaining = Math.Max(0, total - TodayMinutesUsed);
            return $"{FormatMinutes(total)} / day ({FormatMinutes(remaining)} left)";
        }
    }

    public static string FormatMinutes(int minutes)
    {
        if (minutes < 60) return $"{minutes}min";
        var h = minutes / 60;
        var m = minutes % 60;
        return m > 0 ? $"{h}h {m}min" : $"{h}h";
    }

    public static UserRow ForAdmin(string sid, string username) => new()
    {
        Id = -1, Sid = sid, Username = username, IsRestricted = false, IsAdmin = true
    };

    public static UserRow FromDatabase(User user)
    {
        var row = new UserRow
        {
            Id = user.Id, Sid = user.Sid, Username = user.Username,
            IsRestricted = user.IsRestricted, IsAdmin = false
        };
        row.Refresh();
        return row;
    }

    public void Refresh()
    {
        WindowCount = LockoutWindowRepository.GetByUserId(Id).Count;
        DailyMinutes = LimitRepository.GetByUserId(Id)?.DailyMinutes;
        TodayMinutesUsed = UsageRepository.GetMinutes(Id, DateOnly.FromDateTime(DateTime.Now));
    }
}
