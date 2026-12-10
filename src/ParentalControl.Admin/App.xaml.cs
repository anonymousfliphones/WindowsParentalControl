using System.Windows;
using ParentalControl.Admin.Views;
using ParentalControl.Core.Data;

namespace ParentalControl.Admin;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DatabaseManager.Initialize();

        if (MasterCode.Value is not null)
        {
            var dialog = new MasterCodeDialog();
            if (dialog.ShowDialog() != true)
            {
                Shutdown();
                return;
            }
        }

        new MainWindow().Show();
    }
}
