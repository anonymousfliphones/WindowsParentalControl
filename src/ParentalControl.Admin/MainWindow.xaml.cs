using System.Windows;
using System.Windows.Controls.Primitives;
using ParentalControl.Admin.Views;

namespace ParentalControl.Admin;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var menu = SettingsButton.ContextMenu!;
        menu.PlacementTarget = SettingsButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        new ChangePasswordDialog { Owner = this }.ShowDialog();
    }
}
