using GlassLink.Core.Display;
using GlassLink.Core.Net;

var mode = args.Length > 0 ? args[0] : "virtual";
var fps = args.Length > 1 ? int.Parse(args[1]) : 60;
var width = args.Length > 2 ? int.Parse(args[2]) : 2560;
var height = args.Length > 3 ? int.Parse(args[3]) : 1080;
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

    foreach (var item in DisplayManager.GetMonitors())
{
    Console.WriteLine($"monitor {item.GdiDeviceName} current={DisplayManager.GetCurrentMode(item.GdiDeviceName)} rect={item.Rect.Width}x{item.Rect.Height}");
}
Console.WriteLine("set mode: " + DisplayManager.SetMode(monitor.GdiDeviceName, width, height, fps));
Console.WriteLine("current mode: " + DisplayManager.GetCurrentMode(monitor.GdiDeviceName));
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
host.StartStream(monitor, monitor.Rect.Width, monitor.Rect.Height, fps, fps >= 120 ? 35000 : 16000);

using var discovery = new DiscoveryService();
discovery.StartHost(host.Name, 45833, host.DeviceId, host.DeviceType);

Console.WriteLine("DEVICE_ID=" + host.DeviceId + " TYPE=" + host.DeviceType);
Console.Out.Flush();

var quit = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, _) => quit.Set();
AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.Set();
var lastEncoded = 0L;
while (!quit.Wait(1000))
{
    var nowEncoded = host.EncodedFrames;
    Console.WriteLine($"enc fps={nowEncoded - lastEncoded} clients={host.ClientCount}");
    lastEncoded = nowEncoded;
}

host.StopStream();
host.Stop();
session?.Dispose();
Console.WriteLine("bye");
return 0;
