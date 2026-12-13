using System.Collections.ObjectModel;
using System.Security.Principal;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParentalControl.Admin.Services;
using ParentalControl.Core.Data;

namespace ParentalControl.Admin.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly Action<UserRow> _navigateToDetail;

    [ObservableProperty] private ObservableCollection<UserRow> _standardUsers = [];
    [ObservableProperty] private ObservableCollection<UserRow> _adminUsers = [];

    public Dictionary<string, string> SidToUsername { get; private set; } = new();

    public DashboardViewModel(Action<UserRow> navigateToDetail)
    {
        _navigateToDetail = navigateToDetail;
    }

    public void LoadAll() => RefreshUsers();

    [RelayCommand]
    private void RefreshUsers()
    {
        try
        {
            var systemUsers = UserDiscovery.GetAllLocalUsers();

            foreach (var (sid, username, isAdmin) in systemUsers)
            {
                if (isAdmin) continue;
                var existing = UserRepository.GetBySid(sid);
                UserRepository.Upsert(sid, username, existing?.IsRestricted ?? false);
            }

            foreach (var (sid, username, isAdmin) in systemUsers)
            {
                if (!isAdmin) continue;
                UserRepository.DeleteBySid(sid);
            }

            RemoveDeletedAccounts();

            var dbUsers = UserRepository.GetAll();
            var standard = dbUsers.Select(UserRow.FromDatabase).ToList();
            var admins = systemUsers
                .Where(u => u.IsAdmin)
                .Select(u => UserRow.ForAdmin(u.Sid, u.Username))
                .ToList();

            StandardUsers = new ObservableCollection<UserRow>(standard);
            AdminUsers = new ObservableCollection<UserRow>(admins);
            SidToUsername = standard.Concat(admins).ToDictionary(u => u.Sid, u => u.Username);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error loading users: {ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // A local account deleted from Windows stays in the database (with its limits) unless removed here.
    // Only this PC's local accounts are checked, and disabled accounts are kept, so disabling a kid's
    // account for a while doesn't lose their settings.
    private static void RemoveDeletedAccounts()
    {
        var (localSids, machineDomain) = UserDiscovery.GetLocalAccountSids();
        if (machineDomain is null) return;

        foreach (var user in UserRepository.GetAll())
        {
            if (localSids.Contains(user.Sid)) continue;

            string? domain;
            try { domain = new SecurityIdentifier(user.Sid).AccountDomainSid?.Value; }
            catch (ArgumentException) { continue; }

            if (string.Equals(domain, machineDomain, StringComparison.OrdinalIgnoreCase))
                UserRepository.DeleteBySid(user.Sid);
        }
    }

    [RelayCommand]
    private void NavigateToUser(UserRow user) => _navigateToDetail(user);
}
