using CommunityToolkit.Mvvm.ComponentModel;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;

namespace ParentalControl.Admin.ViewModels;

public partial class UserRow : ObservableObject
{
    [ObservableProperty]
    private int _id;

    [ObservableProperty]
    private string _sid = string.Empty;

    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private bool _isRestricted;

    [ObservableProperty]
    private bool _isAdmin;

    public string UserType => IsAdmin ? "Administrator" : "Standard User";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LimitSummary))]
    private int? _dailyMinutes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockoutSummary))]
    private string? _lockoutStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockoutSummary))]
    private string? _lockoutEnd;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LimitSummary))]
    private int _todayMinutesUsed;

    public string LimitSummary
    {
        get
        {
            if (!DailyMinutes.HasValue) return "No limits";
            var total = DailyMinutes.Value;
            var remaining = Math.Max(0, total - TodayMinutesUsed);
            return $"{FormatMinutes(total)} / day ({FormatMinutes(remaining)} remaining)";
        }
    }

    public string LockoutSummary
    {
        get
        {
            if (LockoutStart is not null && LockoutEnd is not null)
                return $"Locked: {LockoutStart} - {LockoutEnd}";
            return "No lockout";
        }
    }

    private static string FormatMinutes(int minutes)
    {
        if (minutes < 60) return $"{minutes}min";
        var h = minutes / 60;
        var m = minutes % 60;
        return m > 0 ? $"{h}h {m}min" : $"{h}h";
    }

    public static UserRow ForAdmin(string sid, string username)
    {
        return new UserRow
        {
            Id = -1,
            Sid = sid,
            Username = username,
            IsRestricted = false,
            IsAdmin = true
        };
    }

    public static UserRow FromDatabase(User user)
    {
        var row = new UserRow
        {
            Id = user.Id,
            Sid = user.Sid,
            Username = user.Username,
            IsRestricted = user.IsRestricted,
            IsAdmin = false
        };

        var limit = LimitRepository.GetByUserId(user.Id);
        if (limit is not null)
        {
            row.DailyMinutes = limit.DailyMinutes;
            row.LockoutStart = limit.ScheduleStart.ToString("h:mm tt");
            row.LockoutEnd = limit.ScheduleEnd.ToString("h:mm tt");
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        var usage = UsageRepository.GetUsage(user.Id, today);
        if (usage is not null)
        {
            row.TodayMinutesUsed = usage.MinutesUsed;
        }

        return row;
    }

    public void RefreshLimits()
    {
        var limit = LimitRepository.GetByUserId(Id);
        if (limit is not null)
        {
            DailyMinutes = limit.DailyMinutes;
            LockoutStart = limit.ScheduleStart.ToString("h:mm tt");
            LockoutEnd = limit.ScheduleEnd.ToString("h:mm tt");
        }
        else
        {
            DailyMinutes = null;
            LockoutStart = null;
            LockoutEnd = null;
        }
    }

    public void RefreshUsage()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var usage = UsageRepository.GetUsage(Id, today);
        TodayMinutesUsed = usage?.MinutesUsed ?? 0;
    }
}
