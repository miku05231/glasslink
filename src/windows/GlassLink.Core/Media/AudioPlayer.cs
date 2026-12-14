using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace GlassLink.Core.Media;

public readonly record struct AudioPlayerStats(
    long Received,
    long Dropped,
    long Underruns,
    long PlayedFrames,
    int BufferedMs,
    double RmsDb);

public sealed class AudioPlayer : IDisposable
{
    private const int PrebufferFrames = 3;
    private const int MaxQueuedFrames = 8;

    private readonly OpusAudioDecoder _decoder = new();
    private readonly object _gate = new();
    private readonly Queue<short[]> _queue = new();
    private readonly BufferedWaveProvider _buffer;
    private readonly WasapiOut _output;
    private readonly Thread _feedThread;
    private readonly byte[] _silence = new byte[AudioFormat.BytesPerFrame];
    private readonly byte[] _pcmBytes = new byte[AudioFormat.BytesPerFrame];
    private volatile bool _running = true;
    private volatile bool _muted;
    private bool _primed;
    private long _received;
    private long _dropped;
    private long _underRuns;
    private long _playedFrames;
    private long _lastPtsUs = -1;
    private double _rmsDb = -120;
    private long _statsTicks;

    public AudioPlayer(int latencyMs = 60)
    {
        LatencyMs = latencyMs;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            OutputDevice = device.FriendlyName;
        }
        catch
        {
            OutputDevice = "默认输出设备";
        }

        _buffer = new BufferedWaveProvider(new WaveFormat(AudioFormat.SampleRate, 16, AudioFormat.Channels))
        {
            BufferLength = AudioFormat.SampleRate * AudioFormat.Channels * 2 * 40 / 1000,
            DiscardOnBufferOverflow = true,
            ReadFully = false
        };

        _output = new WasapiOut(AudioClientShareMode.Shared, latencyMs);
        try
        {
            _output.Init(_buffer);
            _output.Play();
        }
        catch
        {
            _output.Dispose();
            _decoder.Dispose();
            throw;
        }

        _statsTicks = Stopwatch.GetTimestamp();
        _feedThread = new Thread(FeedLoop)
        {
            IsBackground = true,
            Name = "GlassLink.AudioOut",
            Priority = ThreadPriority.AboveNormal
        };
        _feedThread.Start();
    }

    public event Action<AudioPlayerStats>? Stats;

    public bool IsMuted
    {
        get => _muted;
        set => _muted = value;
    }

    public int LatencyMs { get; }
    public string OutputDevice { get; } = string.Empty;
    public long Received => Interlocked.Read(ref _received);
    public long Dropped => Interlocked.Read(ref _dropped);
    public long Underruns => Interlocked.Read(ref _underRuns);
    public long PlayedFrames => Interlocked.Read(ref _playedFrames);

    public void Push(ReadOnlySpan<byte> packet, long ptsUs)
    {
        if (!_running || packet.Length == 0)
        {
            return;
        }

        Interlocked.Increment(ref _received);
        if (_lastPtsUs >= 0 && ptsUs + 200_000 < _lastPtsUs)
        {
            lock (_gate)
            {
                _queue.Clear();
                _primed = false;
            }

            _decoder.Reset();
        }

        _lastPtsUs = ptsUs;

        var pcm = new short[AudioFormat.FrameSamples * AudioFormat.Channels];
        int frames;
        try
        {
            frames = _decoder.Decode(packet, pcm);
        }
        catch
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        if (frames != AudioFormat.FrameSamples)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        _rmsDb = RmsDb(pcm, frames * AudioFormat.Channels);
        lock (_gate)
        {
            while (_queue.Count >= MaxQueuedFrames)
            {
                _queue.Dequeue();
                Interlocked.Increment(ref _dropped);
            }

            _queue.Enqueue(pcm);
            Monitor.Pulse(_gate);
        }
    }

    private void FeedLoop()
    {
        var clock = Stopwatch.StartNew();
        var nextMs = 0.0;
        const double frameMs = AudioFormat.FrameMilliseconds;

        while (_running)
        {
            short[]? frame;
            var underrun = false;
            lock (_gate)
            {
                if (!_primed && _queue.Count >= PrebufferFrames)
                {
                    _primed = true;
                }

                if (_primed && _queue.Count > 0)
                {
                    frame = _queue.Dequeue();
                }
                else
                {
                    frame = null;
                    if (_primed)
                    {
                        _primed = false;
                        underrun = true;
                    }
                }
            }

            if (frame == null)
            {
                if (underrun)
                {
                    Interlocked.Increment(ref _underRuns);
                }

                _buffer.AddSamples(_silence, 0, _silence.Length);
            }
            else
            {
                if (_muted)
                {
                    _buffer.AddSamples(_silence, 0, _silence.Length);
                }
                else
                {
                    Buffer.BlockCopy(frame, 0, _pcmBytes, 0, AudioFormat.BytesPerFrame);
                    _buffer.AddSamples(_pcmBytes, 0, _pcmBytes.Length);
                }

                Interlocked.Add(ref _playedFrames, AudioFormat.FrameSamples);
            }

            var now = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(_statsTicks, now).TotalMilliseconds >= 1000)
            {
                _statsTicks = now;
                Stats?.Invoke(new AudioPlayerStats(
                    Received,
                    Dropped,
                    Underruns,
                    PlayedFrames,
                    (int)_buffer.BufferedDuration.TotalMilliseconds,
                    _rmsDb));
            }

            nextMs += frameMs;
            var elapsed = clock.Elapsed.TotalMilliseconds;
            if (elapsed - nextMs > 200)
            {
                nextMs = elapsed;
            }

            while (_running)
            {
                var remaining = nextMs - clock.Elapsed.TotalMilliseconds;
                if (remaining <= 0)
                {
                    break;
                }

                if (remaining > 1.5)
                {
                    Thread.Sleep((int)(remaining - 1));
                }
                else
                {
                    Thread.SpinWait(120);
                }
            }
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
        if (!_running)
        {
            return;
        }

        _running = false;
        lock (_gate)
        {
            Monitor.PulseAll(_gate);
        }

        try
        {
            _feedThread.Join(400);
        }
        catch
        {
        }

        try
        {
            _output.Stop();
        }
        catch
        {
        }

        _output.Dispose();
        _decoder.Dispose();
    }
}
