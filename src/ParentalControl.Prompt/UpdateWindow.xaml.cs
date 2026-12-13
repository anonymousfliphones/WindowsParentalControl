using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Threading;

namespace ParentalControl.Prompt;

// Shown by the service to admins when an update has been downloaded and verified.
// "Update now" asks the service to install it; "Later" closes it until the next sign-in.
public partial class UpdateWindow : Window
{
    private const string PipeName = "ParentalControl.Grant";

    public UpdateWindow(string version)
    {
        InitializeComponent();
        MessageText.Text = $"Parental Control {version} is ready to install. Your settings are kept, and it only takes a minute.";
    }

    // Bottom-right corner, like a notification.
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Close();

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        Buttons.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        MessageText.Text = "Starting the update...";

        string response;
        try { response = await SendUpdateAsync(); }
        catch (Exception ex) { response = "FAIL Could not reach the Parental Control service (" + ex.Message + ")."; }

        if (response == "OK")
        {
            MessageText.Text = "Updating now. Parental Control will restart by itself in about a minute.";
            // Close quickly: the installer replaces this program's files.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { timer.Stop(); Close(); };
            timer.Start();
            return;
        }

        MessageText.Text = "The update didn't start.";
        ErrorText.Text = response.StartsWith("FAIL ") ? response[5..] : response;
        ErrorText.Visibility = Visibility.Visible;
        Buttons.IsEnabled = true;
    }

    private static async Task<string> SendUpdateAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(cts.Token);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync("UPDATE");
        await writer.WriteLineAsync("");
        return await reader.ReadLineAsync(cts.Token) ?? "";
    }
}
