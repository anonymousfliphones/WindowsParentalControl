using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;

namespace ParentalControl.Admin.ViewModels;

public partial class UserDetailViewModel : ObservableObject
{
    private readonly Action _navigateBack;

    public UserRow User { get; }

    [ObservableProperty] private ObservableCollection<LockoutWindow> _lockoutWindows = [];
    [ObservableProperty] private string _newWindowStart = "";
    [ObservableProperty] private string _newWindowEnd = "";
    [ObservableProperty] private string _newWindowLabel = "";

    [ObservableProperty] private string _dailyLimitMinutes = "";
    [ObservableProperty] private string _usedTodayMinutes = "0";

    public UserDetailViewModel(UserRow user, Dictionary<string, string> sidToUsername, Action navigateBack)
    {
        User = user;
        _navigateBack = navigateBack;
    }

    public void LoadAll() => RefreshUser();

    [RelayCommand] private void GoBack() => _navigateBack();

    [RelayCommand]
    private void RefreshUser()
    {
        User.Refresh();
        LockoutWindows = new ObservableCollection<LockoutWindow>(LockoutWindowRepository.GetByUserId(User.Id));
        DailyLimitMinutes = User.DailyMinutes?.ToString() ?? "";
        UsedTodayMinutes = User.TodayMinutesUsed.ToString();
    }

    [RelayCommand]
    private void SetDailyLimit()
    {
        if (!int.TryParse(DailyLimitMinutes, out var minutes) || minutes < 1 || minutes > 1440)
        {
            MessageBox.Show("Daily limit must be a number of minutes between 1 and 1440 (e.g. 120 = 2 hours).",
                "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        LimitRepository.Upsert(new LimitConfig { UserId = User.Id, DailyMinutes = minutes });
        UpdateRestricted();
        RefreshUser();
    }

    [RelayCommand]
    private void RemoveDailyLimit()
    {
        LimitRepository.Delete(User.Id);
        UpdateRestricted();
        RefreshUser();
    }

    [RelayCommand]
    private void SetUsedToday()
    {
        if (!int.TryParse(UsedTodayMinutes, out var minutes) || minutes < 0)
        {
            MessageBox.Show("Minutes used today must be 0 or more.", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        UsageRepository.SetMinutes(User.Id, DateOnly.FromDateTime(DateTime.Now), minutes);
        RefreshUser();
    }

    [RelayCommand]
    private void AddWindow()
    {
        if (!TimeOnly.TryParse(NewWindowStart, out var start) ||
            !TimeOnly.TryParse(NewWindowEnd, out var end))
        {
            MessageBox.Show("Invalid time format. Use h:mm AM/PM (e.g. 10:00 PM).", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (start == end)
        {
            MessageBox.Show("Start and end cannot be the same time.", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        LockoutWindowRepository.Add(new LockoutWindow
        {
            UserId = User.Id,
            WindowStart = start,
            WindowEnd = end,
            Label = NewWindowLabel.Trim()
        });

        NewWindowStart = "";
        NewWindowEnd = "";
        NewWindowLabel = "";
        UpdateRestricted();
        RefreshUser();
    }

    [RelayCommand]
    private void DeleteWindow(int windowId)
    {
        LockoutWindowRepository.Delete(windowId);
        UpdateRestricted();
        RefreshUser();
    }

    [RelayCommand]
    private void RemoveAllWindows()
    {
        var result = MessageBox.Show(
            $"Remove all lockout windows for {User.Username}?",
            "Confirm", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        LockoutWindowRepository.DeleteAllForUser(User.Id);
        UpdateRestricted();
        RefreshUser();
    }

    // A user is restricted while they have a daily limit or at least one lockout window.
    private void UpdateRestricted()
    {
        var restricted = LimitRepository.GetByUserId(User.Id) is not null
                         || LockoutWindowRepository.GetByUserId(User.Id).Count > 0;
        UserRepository.SetRestricted(User.Id, restricted);
        User.IsRestricted = restricted;
    }
}
