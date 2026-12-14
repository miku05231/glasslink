using System;
using System.Diagnostics;
using System.Threading;

namespace GlassLink.Core.Media;

public readonly record struct AudioPacket(byte[] Data, long PtsUs, int Samples);

public readonly record struct AudioStreamStats(long Frames, long Bytes, double RmsDb);

public sealed class AudioStreamer : IDisposable
{
    private readonly object _gate = new();
    private readonly SystemAudioCapture _capture = new();
    private readonly OpusAudioEncoder _encoder;
    private readonly short[] _pending = new short[AudioFormat.FrameSamples * AudioFormat.Channels];
    private int _pendingFrames;
    private long _frames;
    private long _bytes;
    private long _encodedSamples;
    private double _rmsDb = -120;
    private long _statsTicks;
    private volatile bool _running;

    public AudioStreamer(int bitrateKbps = 72)
    {
        _encoder = new OpusAudioEncoder(bitrateKbps);
    }

    public event Action<AudioPacket>? PacketReady;
    public event Action<string>? Faulted;
    public event Action<AudioStreamStats>? Stats;

    public bool IsRunning => _running;
    public string DeviceName => _capture.DeviceName;
    public int SourceSampleRate => _capture.SourceSampleRate;
    public int SourceChannels => _capture.SourceChannels;
    public string? LastError { get; private set; }

    public bool Start()
    {
        if (_running)
        {
            return true;
        }

        _frames = 0;
        _bytes = 0;
        _encodedSamples = 0;
        _pendingFrames = 0;
        _rmsDb = -120;
        _statsTicks = Stopwatch.GetTimestamp();
        _capture.SamplesReady += OnSamples;
        _capture.Faulted += OnCaptureFaulted;
        if (!_capture.Start())
        {
            _capture.SamplesReady -= OnSamples;
            _capture.Faulted -= OnCaptureFaulted;
            LastError ??= "无法打开系统声音回环设备";
            return false;
        }

        _running = true;
        return true;
    }

    public void Stop()
    {
        _running = false;
        _capture.SamplesReady -= OnSamples;
        _capture.Faulted -= OnCaptureFaulted;
        _capture.Stop();
    }

    private void OnCaptureFaulted(string message)
    {
        LastError = message;
        if (!_running)
        {
            return;
        }

        _running = false;
        Faulted?.Invoke(message);
    }

    private void OnSamples(short[] samples, int frames)
    {
        lock (_gate)
        {
            var offset = 0;
            while (offset < frames && _running)
            {
                var take = Math.Min(AudioFormat.FrameSamples - _pendingFrames, frames - offset);
                Array.Copy(samples, offset * AudioFormat.Channels, _pending, _pendingFrames * AudioFormat.Channels, take * AudioFormat.Channels);
                _pendingFrames += take;
                offset += take;
                if (_pendingFrames == AudioFormat.FrameSamples)
                {
                    EncodeFrame();
                    _pendingFrames = 0;
                }
            }
        }
    }

    private void EncodeFrame()
    {
        byte[] packet;
        try
        {
            packet = _encoder.Encode(_pending.AsSpan(0, AudioFormat.FrameSamples * AudioFormat.Channels), AudioFormat.FrameSamples);
        }
        catch (Exception ex)
        {
            _running = false;
            Faulted?.Invoke("Opus 编码失败: " + ex.Message);
            return;
        }

        var ptsUs = _encodedSamples * 1_000_000L / AudioFormat.SampleRate;
        _encodedSamples += AudioFormat.FrameSamples;
        _frames++;
        _bytes += packet.Length;
        _rmsDb = RmsDb(_pending, AudioFormat.FrameSamples * AudioFormat.Channels);
        PacketReady?.Invoke(new AudioPacket(packet, ptsUs, AudioFormat.FrameSamples));

        var now = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(_statsTicks, now).TotalMilliseconds >= 1000)
        {
            _statsTicks = now;
            Stats?.Invoke(new AudioStreamStats(_frames, _bytes, _rmsDb));
        }
    }

    private static double RmsDb(short[] pcm, int count)
    {
        double sum = 0;
        for (var i = 0; i < count; i++)
        {
            sum += (double)pcm[i] * pcm[i];
        }

        var rms = Math.Sqrt(sum / count);
        return rms <= 0 ? -120 : 20 * Math.Log10(rms / 32768.0);
    }

    public void Dispose()
    {
        Stop();
        _encoder.Dispose();
        _capture.Dispose();
    }
}
