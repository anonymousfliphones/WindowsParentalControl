using System.IO;
using System.IO.Pipes;
using System.Windows;
using Microsoft.Toolkit.Uwp.Notifications;

namespace ParentalControl.Prompt;

public partial class App : Application
{
    private const string PipeName = "ParentalControl.Grant";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Clicks on the update notification arrive here, whether this process showed it or Windows
        // started this program again because the notification was clicked later.
        ToastNotificationManagerCompat.OnActivated += toast =>
            Dispatcher.Invoke(() => HandleNotificationClick(ToastArguments.Parse(toast.Argument)));

        if (ToastNotificationManagerCompat.WasCurrentProcessToastActivated())
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;   // OnActivated decides what to show
            return;
        }

        // "--update <version>": tell an admin that an update is ready (shown by the service to admins only).
        var updateIndex = Array.IndexOf(e.Args, "--update");
        if (updateIndex >= 0 && updateIndex + 1 < e.Args.Length)
        {
            ShowUpdateNotification(e.Args[updateIndex + 1]);
            return;
        }

        var reason = "Computer time is over.";
        var seconds = 120;
        var fullscreen = false;
        for (var i = 0; i < e.Args.Length; i++)
        {
            var hasValue = i + 1 < e.Args.Length;
            if (e.Args[i] == "--reason" && hasValue) reason = e.Args[++i];
            else if (e.Args[i] == "--seconds" && hasValue && int.TryParse(e.Args[i + 1], out var s)) { seconds = s; i++; }
            else if (e.Args[i] == "--fullscreen") fullscreen = true;
        }

        new PromptWindow(reason, seconds, fullscreen).Show();
    }

    // A Windows notification (bottom-right, stays in the notification center for a day).
    // If Windows notifications can't be shown, the small update window is shown instead.
    private void ShowUpdateNotification(string version)
    {
        try
        {
            new ToastContentBuilder()
                .AddArgument("action", "open")
                .AddArgument("version", version)
                .AddText("Parental Control update available")
                .AddText($"Version {version} is ready to install. Your settings are kept.")
                .AddButton(new ToastButton()
                    .SetContent("Update now")
                    .AddArgument("action", "update")
                    .AddArgument("version", version))
                .AddButton(new ToastButtonDismiss("Later"))
                .Show(toast =>
                {
                    toast.Tag = "update";
                    toast.Group = "parental-control";
                    toast.ExpirationTime = DateTimeOffset.Now.AddDays(1);
                });
            Shutdown();
        }
        catch
        {
            new UpdateWindow(version).Show();
        }
    }

    private async void HandleNotificationClick(ToastArguments args)
    {
        args.TryGetValue("version", out var version);
        args.TryGetValue("action", out var action);

        if (action != "update")
        {
            // Clicked the notification itself: show the update window (Update now / Later).
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            new UpdateWindow(version ?? "").Show();
            return;
        }

        string response;
        try { response = await SendUpdateAsync(); }
        catch (Exception ex) { response = "FAIL Could not reach the Parental Control service (" + ex.Message + ")."; }

        try
        {
            new ToastContentBuilder()
                .AddText(response == "OK" ? "Updating Parental Control" : "The update didn't start")
                .AddText(response == "OK"
                    ? "It will restart by itself in about a minute. Your settings are kept."
                    : (response.StartsWith("FAIL ") ? response[5..] : response))
                .Show(toast => { toast.Tag = "update"; toast.Group = "parental-control"; });
        }
        catch { }
        Shutdown();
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
