using System;
using System.IO;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace GlassLink;

public static class Program
{
    private static readonly string LogPath = ResolveLogPath();

    private static string ResolveLogPath()
    {
        var custom = Environment.GetEnvironmentVariable("GLASSLINK_LOG");
        return !string.IsNullOrWhiteSpace(custom)
            ? custom
            : Path.Combine(Path.GetTempPath(), "glasslink-win.log");
    }

    public static string[] StartupArgs { get; private set; } = Array.Empty<string>();

    [STAThread]
    public static void Main(string[] args)
    {
        StartupArgs = args;
        try
        {
            Log("main start " + string.Join(' ', args));
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(p =>
            {
                Log("application start callback");
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
                Log("app created");
            });
        }
        catch (Exception ex)
        {
            Log("fatal: " + ex);
        }
    }

    internal static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}\n");
        }
        catch
        {
        }
    }
}
