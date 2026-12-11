using System.Windows;
using ParentalControl.Core.Security;
using ParentalControl.Admin.Views;
using ParentalControl.Core.Data;

namespace ParentalControl.Admin;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Closing the password dialog would otherwise end the app before the dashboard opens.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        DatabaseManager.Initialize();

        Window gate = AdminPassword.IsSet() ? new MasterCodeDialog() : new WelcomeDialog();
        if (gate.ShowDialog() != true) { Shutdown(); return; }

        var main = new MainWindow();
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.Show();
    }
}
