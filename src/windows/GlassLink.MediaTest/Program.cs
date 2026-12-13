using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using GlassLink.Core.Media;

var outputIndex = args.Length > 0 ? int.Parse(args[0]) : 0;
var seconds = args.Length > 1 ? int.Parse(args[1]) : 5;
var width = args.Length > 2 ? int.Parse(args[2]) : 1920;
var height = args.Length > 3 ? int.Parse(args[3]) : 1080;
var bitrate = args.Length > 4 ? int.Parse(args[4]) : 16000;

var outPath = Path.Combine(AppContext.BaseDirectory, "capture.h264");
var bmpPath = Path.Combine(AppContext.BaseDirectory, "last-frame.bmp");
var frames = 0;
var bytes = 0L;
var keyFrames = 0;
var decoded = 0;
var decodeMs = 0.0;
DecodedFrame? lastFrame = null;
var sw = Stopwatch.StartNew();

using var decoder = new H264Decoder();
using var encoder = new ScreenEncoder();
encoder.Faulted += message =>
{
    Console.Error.WriteLine("FAULT: " + message);
};
encoder.FrameReady += frame =>
{
    Interlocked.Increment(ref frames);
    Interlocked.Add(ref bytes, frame.Data.Length);
    if (frame.KeyFrame)
    {
        Interlocked.Increment(ref keyFrames);
    }

    using (var stream = new FileStream(outPath, FileMode.Append, FileAccess.Write, FileShare.Read))
    {
        stream.Write(frame.Data);
    }

    var t0 = Stopwatch.GetTimestamp();
    var picture = decoder.Decode(frame.Data, frame.PtsUs, frame.KeyFrame);
    if (picture != null)
    {
        Interlocked.Increment(ref decoded);
        decodeMs += Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        lastFrame = picture;
    }
};

Console.WriteLine($"encoder start: output={outputIndex} {width}x{height}@{60}fps {bitrate}kbps");
encoder.Start(outputIndex, width, height, 60, bitrate);

var stopAt = DateTime.UtcNow.AddSeconds(seconds);
while (DateTime.UtcNow < stopAt)
{
    Thread.Sleep(200);
}

encoder.Stop();
sw.Stop();

if (lastFrame != null)
{
    WriteBmp(bmpPath, lastFrame);
}

var info = new FileInfo(outPath);
Console.WriteLine($"encoder={encoder.EncoderName} frames={frames} key={keyFrames} bytes={bytes} file={info.Length} elapsed={sw.ElapsedMilliseconds}ms");
Console.WriteLine($"avg fps={frames / Math.Max(0.001, sw.Elapsed.TotalSeconds):F1}");
Console.WriteLine($"decoded={decoded} avgDecodeMs={decodeMs / Math.Max(1, decoded):F2}");
if (lastFrame != null)
{
    Console.WriteLine($"last frame={lastFrame.Width}x{lastFrame.Height} bmp={bmpPath}");
}
Console.WriteLine("output=" + outPath);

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
