using System.ServiceProcess;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParentalControl.Core;
using ParentalControl.Core.Data;

namespace ParentalControl.Admin.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private const string ServiceName = "ParentalControl.Service";

    private readonly DashboardViewModel _dashboardVm;
    private readonly DispatcherTimer _serviceTimer;

    [ObservableProperty]
    private ObservableObject _currentView = null!;

    [ObservableProperty]
    private string _serviceStatusText = "Service: ...";

    [ObservableProperty]
    private SolidColorBrush _serviceStatusColor = Brushes.Gray;

    [ObservableProperty]
    private bool _isServiceRunning;

    // An update the service has downloaded and verified, waiting to be installed (null if none).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate))]
    private string? _updateVersion;

    public bool HasUpdate => UpdateVersion is not null;

    public MainViewModel()
    {
        _dashboardVm = new DashboardViewModel(NavigateToUserDetail);
        CurrentView = _dashboardVm;
        _dashboardVm.LoadAll();

        UpdateServiceStatus();
        _serviceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _serviceTimer.Tick += (_, _) => UpdateServiceStatus();
        _serviceTimer.Start();
    }

    public void StopServicePolling() => _serviceTimer.Stop();

    private void UpdateServiceStatus()
    {
        UpdateVersion = UpdateInfoFile.ReadyVersion();
        try
        {
            using var sc = new ServiceController(ServiceName);
            sc.Refresh();
            if (sc.Status == ServiceControllerStatus.Running)
            {
                ServiceStatusText = "Service: Up";
                ServiceStatusColor = Brushes.Green;
                IsServiceRunning = true;
            }
            else
            {
                ServiceStatusText = "Service: Down";
                ServiceStatusColor = Brushes.Red;
                IsServiceRunning = false;
            }
        }
        catch (InvalidOperationException)
        {
            ServiceStatusText = "Service: Down";
            ServiceStatusColor = Brushes.Red;
            IsServiceRunning = false;
        }
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (UpdateVersion is not { } version) return;
        var answer = MessageBox.Show(
            $"Install Parental Control {version} now?\n\nThis window will close while it updates. Your settings are kept. " +
            "Open Parental Control again in about a minute.",
            "Update Parental Control", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        string response;
        try { response = await ServicePipe.SendAsync("UPDATE", "", TimeSpan.FromSeconds(15)); }
        catch (Exception ex) { response = "FAIL Could not reach the Parental Control service (" + ex.Message + ")."; }

        if (response == "OK")
            MessageBox.Show("Updating now. This window will close in a moment.", "Update Parental Control",
                MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show("The update didn't start: " + (response.StartsWith("FAIL ") ? response[5..] : response),
                "Update Parental Control", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void NavigateToUserDetail(UserRow user)
    {
        var detailVm = new UserDetailViewModel(user, _dashboardVm.SidToUsername, NavigateBack);
        CurrentView = detailVm;
        detailVm.LoadAll();
    }

    private void NavigateBack()
    {
        _dashboardVm.LoadAll();
        CurrentView = _dashboardVm;
    }
}
