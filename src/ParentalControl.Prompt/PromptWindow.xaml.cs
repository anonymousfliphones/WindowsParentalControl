using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ParentalControl.Prompt;

public partial class PromptWindow : Window
{
    private const string PipeName = "ParentalControl.Grant";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DateTime _deadline;
    private bool _allowClose;

    public PromptWindow(string reason, int seconds, bool fullscreen)
    {
        InitializeComponent();
        if (fullscreen)
        {
            // Covers the whole screen (taskbar included) so nothing else can be used.
            SizeToContent = SizeToContent.Manual;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            ShowInTaskbar = false;
            Root.Background = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x24));
        }
        ReasonText.Text = reason;
        _deadline = DateTime.UtcNow.AddSeconds(seconds);
        _timer.Tick += (_, _) => UpdateCountdown();
        UpdateCountdown();
        _timer.Start();
        Loaded += (_, _) => { Activate(); PasswordBox.Focus(); };
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose) e.Cancel = true;
    }

    private void UpdateCountdown()
    {
        var left = _deadline - DateTime.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            _timer.Stop();
            CountdownText.Text = "Locking now…";
            GrantPanel.IsEnabled = false;
            CloseSoon(TimeSpan.FromSeconds(8));
            return;
        }
        CountdownText.Text = $"Locking in {(int)left.TotalMinutes}:{left.Seconds:00}";
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        MinutesBox.Text = (string)((Button)sender).Tag;
        PasswordBox.Focus();
    }

    private void PasswordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = GiveAsync();
    }

    private void Give_Click(object sender, RoutedEventArgs e) => _ = GiveAsync();

    private async Task GiveAsync()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!int.TryParse(MinutesBox.Text.Trim(), out var minutes) || minutes < 1 || minutes > 1440)
        {
            ShowError("Enter between 1 and 1440 minutes.");
            return;
        }
        if (PasswordBox.Password.Length == 0)
        {
            ShowError("Enter the admin password.");
            return;
        }

        GiveButton.IsEnabled = false;
        try
        {
            var response = await SendAsync(minutes, PasswordBox.Password);
            if (response == "OK")
            {
                _timer.Stop();
                GrantPanel.Visibility = Visibility.Collapsed;
                CountdownText.Visibility = Visibility.Collapsed;
                DoneText.Text = $"{minutes} minutes added. Enjoy!";
                DoneText.Visibility = Visibility.Visible;
                CloseSoon(TimeSpan.FromSeconds(2));
                return;
            }
            ShowError(response.StartsWith("FAIL ") ? response[5..] : "Something went wrong. Try again.");
            PasswordBox.Clear();
            PasswordBox.Focus();
        }
        catch (Exception)
        {
            ShowError("Couldn't reach the Parental Control service.");
        }
        finally
        {
            GiveButton.IsEnabled = true;
        }
    }

    private static async Task<string> SendAsync(int minutes, string password)
    {
        using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await pipe.ConnectAsync(cts.Token);

        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(minutes.ToString());
        await writer.WriteLineAsync(password);
        return await reader.ReadLineAsync(cts.Token) ?? "";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void CloseSoon(TimeSpan delay)
    {
        var t = new DispatcherTimer { Interval = delay };
        t.Tick += (_, _) => { t.Stop(); _allowClose = true; Close(); };
        t.Start();
    }
}
