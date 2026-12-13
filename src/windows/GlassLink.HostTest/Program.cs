using GlassLink.Core.Display;
using GlassLink.Core.Net;

var mode = args.Length > 0 ? args[0] : "virtual";
MonitorInfo? monitor;
VirtualDisplaySession? session = null;

if (mode == "virtual")
{
    session = VirtualDisplaySession.TryStart(out var error);
    if (session == null)
    {
        Console.WriteLine("VDD failed: " + error);
        return 1;
    }

    monitor = session.WaitForMonitor(TimeSpan.FromSeconds(8));
    if (monitor == null)
    {
        Console.WriteLine("virtual monitor not found");
        return 2;
    }

    Console.WriteLine("set mode: " + DisplayManager.SetMode(monitor.GdiDeviceName, 2560, 1080, 60));
    Thread.Sleep(1200);
    monitor = DisplayManager.FindParsecMonitor() ?? monitor;
}
else
{
    monitor = DisplayManager.GetMonitors().FirstOrDefault(m => !m.IsVirtualParsec);
}

if (monitor == null)
{
    Console.WriteLine("no monitor");
    return 3;
}

Console.WriteLine("monitor=" + monitor);

using var host = new HostServer();
host.Name = Environment.MachineName;
host.StatusChanged += message => Console.WriteLine("status: " + message);
host.Faulted += message => Console.WriteLine("fault: " + message);
host.Start(45833);
host.StartStream(monitor, monitor.Rect.Width, monitor.Rect.Height, 60, 16000);

using var discovery = new DiscoveryService();
discovery.StartHost(host.Name, 45833);

Console.WriteLine("PIN=" + host.Pin);
Console.Out.Flush();

var quit = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, _) => quit.Set();
AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.Set();
quit.Wait();

host.StopStream();
host.Stop();
session?.Dispose();
Console.WriteLine("bye");
return 0;
