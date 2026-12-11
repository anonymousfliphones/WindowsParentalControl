using System.Windows;

namespace ParentalControl.Prompt;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
}
