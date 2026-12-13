using System.Diagnostics;
using GlassLink.Core.Display;
using GlassLink.Core.Media;

Console.WriteLine("== monitors before ==");
foreach (var monitor in DisplayManager.GetMonitors())
{
    Console.WriteLine($"  {monitor} dxgi={DisplayManager.GetDxgiOutputIndex(monitor.GdiDeviceName)}");
}

using var session = VirtualDisplaySession.TryStart(out var error);
if (session == null)
{
    Console.WriteLine("VDD start failed: " + error);
    return 1;
}

Console.WriteLine("virtual display added, waiting for monitor...");
var parsec = session.WaitForMonitor(TimeSpan.FromSeconds(8));
if (parsec == null)
{
    Console.WriteLine("ParsecVDA monitor did not appear");
    return 2;
}

Console.WriteLine($"virtual monitor: {parsec}");
var dxgi = DisplayManager.GetDxgiOutputIndex(parsec.GdiDeviceName);
Console.WriteLine($"dxgi output index: {dxgi}");

Console.WriteLine("modes:");
foreach (var mode in DisplayManager.GetModes(parsec.GdiDeviceName).Take(20))
{
    Console.WriteLine($"  {mode.Width}x{mode.Height}@{mode.Hz}");
}

Console.WriteLine("set mode 2560x1080@60: " + DisplayManager.SetMode(parsec.GdiDeviceName, 2560, 1080, 60));
Thread.Sleep(1200);

parsec = DisplayManager.FindParsecMonitor();
Console.WriteLine($"monitor after mode: {parsec}");

var captureWidth = parsec?.Rect.Width ?? 2560;
var captureHeight = parsec?.Rect.Height ?? 1080;
var outputIndex = dxgi >= 0 ? dxgi : 1;
var bmpPath = Path.Combine(AppContext.BaseDirectory, "virtual-frame.bmp");
var frames = 0;
DecodedFrame? last = null;

using var decoder = new H264Decoder();
using var encoder = new ScreenEncoder();
encoder.Faulted += message => Console.WriteLine("ENCODER FAULT: " + message);
encoder.FrameReady += frame =>
{
    frames++;
    var picture = decoder.Decode(frame.Data, frame.PtsUs, frame.KeyFrame);
    if (picture != null)
    {
        last = picture;
    }
};

Console.WriteLine($"capture output={outputIndex} {captureWidth}x{captureHeight}");
encoder.Start(outputIndex, captureWidth, captureHeight, 60, 12000);
Thread.Sleep(3000);
encoder.Stop();
Console.WriteLine($"captured frames={frames} encoder={encoder.EncoderName}");

if (last != null)
{
    WriteBmp(bmpPath, last);
    Console.WriteLine("bmp=" + bmpPath);
}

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

return 0;
