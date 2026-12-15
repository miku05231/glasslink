using System;
using System.Linq;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace GlassLink;

public partial class App : Application
{
    private Window? _window;
    private TrayIcon? _tray;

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
                var main = new MainWindow();
                main.SetTrayTip = tip => _tray?.UpdateTip(tip);
                main.HintToTray = () => _tray?.ShowBalloon("GlassLink 仍在后台运行", "点击托盘图标可重新打开，右键可选择退出。");
                main.Closed += (_, _) => DisposeTray();
                _window = main;
                _tray = new TrayIcon("GlassLink · 远程协助", ShowMainWindow, ExitApp);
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

    private void ShowMainWindow()
    {
        if (_window == null)
        {
            return;
        }

        if (_window.AppWindow.Presenter is OverlappedPresenter presenter &&
            presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }

        _window.AppWindow.Show();
        _window.Activate();
    }

    private void ExitApp()
    {
        DisposeTray();
        if (_window is MainWindow main)
        {
            main.AllowClose = true;
        }

        _window?.Close();
        Application.Current.Exit();
    }

    private void DisposeTray()
    {
        _tray?.Dispose();
        _tray = null;
    }
}
