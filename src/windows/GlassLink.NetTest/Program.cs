using System.Diagnostics;
using GlassLink.Core.Display;
using GlassLink.Core.Media;
using GlassLink.Core.Net;

var monitor = DisplayManager.GetMonitors().FirstOrDefault(m => !m.IsVirtualParsec);
if (monitor == null)
{
    Console.WriteLine("no display");
    return 1;
}

Console.WriteLine($"capture monitor: {monitor}");

using var host = new HostServer();
host.StatusChanged += message => Console.WriteLine("host: " + message);
host.Faulted += message => Console.WriteLine("host fault: " + message);
host.Start(45833);
host.StartStream(monitor, 1280, 720, 60, 8000);
Console.WriteLine("deviceId=" + host.DeviceId + " type=" + host.DeviceType);

using var cts = new CancellationTokenSource();
var client = await ClientSession.ConnectAsync("127.0.0.1", 45833, "NetTest", cts.Token);
Console.WriteLine("client connected: " + client.Name);

var frames = 0;
DecodedFrame? last = null;
client.FrameReady += frame =>
{
    frames++;
    last = frame;
};
client.DisplayReceived += display =>
    Console.WriteLine($"display: {display.Width}x{display.Height}@{display.Fps}");
client.Closed += reason => Console.WriteLine("client closed: " + reason);
client.StatsReceived += stats => Console.WriteLine($"host stats: fps={stats.Fps:F1}");

await Task.Delay(4000);
client.Dispose();
host.StopStream();
host.Stop();

Console.WriteLine($"received frames={frames}");

if (last != null)
{
    var path = Path.Combine(AppContext.BaseDirectory, "net-frame.bmp");
    WriteBmp(path, last);
    Console.WriteLine("bmp=" + path);
}

return 0;

static void WriteBmp(string path, DecodedFrame frame)
{
    var width = frame.Width;
    var height = frame.Height;
    var stride = width * 4;
    var imageSize = stride * height;
    using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
    using var writer = new BinaryWriter(stream);
    writer.Write((byte)'B');
    writer.Write((byte)'M');
    writer.Write(54 + imageSize);
    writer.Write(0);
    writer.Write(54);
    writer.Write(40);
    writer.Write(width);
    writer.Write(height);
    writer.Write((short)1);
    writer.Write((short)32);
    writer.Write(0);
    writer.Write(imageSize);
    writer.Write(2835);
    writer.Write(2835);
    writer.Write(0);
    writer.Write(0);
    for (var y = height - 1; y >= 0; y--)
    {
        writer.Write(frame.Bgra, y * stride, stride);
    }
}
