using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GlassLink.Core.Media;

if (args.Length > 0 && args[0] == "player")
{
    return RunPlayer(args.Length > 1 ? int.Parse(args[1]) : 10);
}

if (args.Length > 0 && args[0] == "capture")
{
    return RunCapture(args.Length > 1 ? int.Parse(args[1]) : 5);
}

return RunCodec();

static int RunCapture(int seconds)
{
    using var streamer = new AudioStreamer();
    var packets = 0;
    var bytes = 0;
    streamer.PacketReady += packet =>
    {
        packets++;
        bytes += packet.Data.Length;
    };
    streamer.Stats += stats => Console.WriteLine($"frames={stats.Frames} bytes={stats.Bytes} rms={stats.RmsDb:F1}dB");
    if (!streamer.Start())
    {
        Console.WriteLine("FAIL start: " + streamer.LastError);
        return 1;
    }

    Console.WriteLine($"device=\"{streamer.DeviceName}\" {streamer.SourceSampleRate}Hz/{streamer.SourceChannels}ch");
    Thread.Sleep(seconds * 1000);
    streamer.Stop();
    Console.WriteLine($"packets={packets} bytes={bytes} expected>={seconds * 45}");
    return packets >= seconds * 45 ? 0 : 1;
}

static int RunCodec()
{
    const double toneHz = 440;
    const double amplitude = 0.5;
    const int frameCount = 50;

    using var encoder = new OpusAudioEncoder(72);
    using var decoder = new OpusAudioDecoder();

    var pcm = new short[AudioFormat.FrameSamples * AudioFormat.Channels];
    var decoded = new short[AudioFormat.FrameSamples * AudioFormat.Channels];
    var samples = 0;
    var bytes = 0;
    var minPacket = int.MaxValue;
    var maxPacket = 0;
    double sumSquares = 0;
    var zeroCrossings = 0;
    short? previous = null;

    for (var frame = 0; frame < frameCount; frame++)
    {
        for (var i = 0; i < AudioFormat.FrameSamples; i++)
        {
            var t = (frame * AudioFormat.FrameSamples + i) / (double)AudioFormat.SampleRate;
            var value = (short)(Math.Sin(2 * Math.PI * toneHz * t) * 32767 * amplitude);
            pcm[i * 2] = value;
            pcm[i * 2 + 1] = value;
        }

        var packet = encoder.Encode(pcm, AudioFormat.FrameSamples);
        bytes += packet.Length;
        minPacket = Math.Min(minPacket, packet.Length);
        maxPacket = Math.Max(maxPacket, packet.Length);

        var count = decoder.Decode(packet, decoded);
        if (count != AudioFormat.FrameSamples)
        {
            Console.WriteLine($"FAIL decoded frames={count} expected={AudioFormat.FrameSamples}");
            return 1;
        }

        for (var i = 0; i < count * AudioFormat.Channels; i += AudioFormat.Channels)
        {
            var sample = decoded[i];
            sumSquares += (double)sample * sample;
            if (previous.HasValue && (previous.Value < 0) != (sample < 0))
            {
                zeroCrossings++;
            }

            previous = sample;
        }

        samples += count;
    }

    var rms = Math.Sqrt(sumSquares / samples);
    var rmsDb = 20 * Math.Log10(rms / 32768.0);
    var expectedCrossings = toneHz * 2 * samples / (double)AudioFormat.SampleRate;
    var expectedRms = 32767 * amplitude / Math.Sqrt(2);

    Console.WriteLine($"opus encode/decode {frameCount} frames · {samples} samples/ch · {samples * AudioFormat.Channels} samples");
    Console.WriteLine($"packet bytes min={minPacket} max={maxPacket} avg={bytes / frameCount} total={bytes}");
    Console.WriteLine($"rms={rms:F1} ({rmsDb:F1} dBFS) expected~{expectedRms:F1}");
    Console.WriteLine($"zero crossings={zeroCrossings} expected~{expectedCrossings:F0}");

    var ok = samples == frameCount * AudioFormat.FrameSamples
             && rms > 8000
             && rms < 14000
             && Math.Abs(zeroCrossings - expectedCrossings) < expectedCrossings * 0.1
             && maxPacket <= AudioFormat.MaxPacketBytes;

    Console.WriteLine(ok ? "PASS" : "FAIL");
    return ok ? 0 : 1;
}

static int RunPlayer(int seconds)
{
    using var encoder = new OpusAudioEncoder(72);
    using var player = new AudioPlayer();
    var packets = new List<byte[]>();
    var pcm = new short[AudioFormat.FrameSamples * AudioFormat.Channels];
    for (var frame = 0; frame < 50; frame++)
    {
        for (var i = 0; i < AudioFormat.FrameSamples; i++)
        {
            var t = (frame * AudioFormat.FrameSamples + i) / (double)AudioFormat.SampleRate;
            var value = (short)(Math.Sin(2 * Math.PI * 440 * t) * 32767 * 0.5);
            pcm[i * 2] = value;
            pcm[i * 2 + 1] = value;
        }

        packets.Add(encoder.Encode(pcm, AudioFormat.FrameSamples));
    }

    var last = default(AudioPlayerStats);
    player.Stats += stats =>
    {
        last = stats;
        Console.WriteLine($"t={stats.PlayedFrames / 48.0:F1}s received={stats.Received} played={stats.PlayedFrames} dropped={stats.Dropped} underrun={stats.Underruns} buffered={stats.BufferedMs}ms rms={stats.RmsDb:F1}dB");
    };

    Console.WriteLine($"device=\"{player.OutputDevice}\" latency={player.LatencyMs}ms");
    var clock = Stopwatch.StartNew();
    var sent = 0;
    while (clock.Elapsed.TotalSeconds < seconds)
    {
        var due = (int)(clock.Elapsed.TotalSeconds * 50);
        while (sent < due)
        {
            player.Push(packets[sent % packets.Count], sent * 20_000L);
            sent++;
        }

        Thread.Sleep(2);
    }

    Thread.Sleep(300);
    Console.WriteLine($"sent={sent} received={player.Received} played={player.PlayedFrames} dropped={player.Dropped} underrun={player.Underruns} buffered={last.BufferedMs}ms");
    return player.Received >= sent - 2 && player.PlayedFrames > AudioFormat.SampleRate * (seconds - 2) ? 0 : 1;
}
