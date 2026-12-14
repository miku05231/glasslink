using System;
using System.Linq;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace GlassLink;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Program.Log("xaml unhandled: " + e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Program.Log("onlaunched enter");
        try
        {
            var startup = Program.StartupArgs;
            if (startup.Length >= 2 && startup[0] == "--connect")
            {
                var port = startup.Length >= 4 ? int.Parse(startup[3]) : 45833;
                _window = new ViewerWindow(startup[1], port, startup.Length >= 3 ? startup[2] : string.Empty);
            }
            else
            {
                _window = new MainWindow();
            }

            Program.Log("window constructed");
            _window.Activate();
            if (_window.AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }
            Program.Log("window activated");
        }
        catch (Exception ex)
        {
            Program.Log("launch failed: " + ex);
            throw;
        }
    }
}
