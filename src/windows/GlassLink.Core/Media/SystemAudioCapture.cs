using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace GlassLink.Core.Media;

public sealed class SystemAudioCapture : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    private readonly object _gate = new();
    private WasapiCapture? _capture;
    private MMDevice? _device;
    private float[] _floats = Array.Empty<float>();
    private float[] _stereo = Array.Empty<float>();
    private short[] _pcm = Array.Empty<short>();
    private float[] _previous = new float[Channels];
    private double _position;
    private volatile bool _running;

    public event Action<short[], int>? SamplesReady;
    public event Action<string>? Faulted;

    public bool IsRunning => _running;
    public string DeviceName { get; private set; } = string.Empty;
    public int SourceSampleRate { get; private set; }
    public int SourceChannels { get; private set; }

    public bool Start()
    {
        if (_running)
        {
            return true;
        }

        try
        {
            var enumerator = new MMDeviceEnumerator();
            try
            {
                _device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            finally
            {
                enumerator.Dispose();
            }

            DeviceName = _device.FriendlyName;
            var mix = _device.AudioClient.MixFormat;
            var format = mix is WaveFormatExtensible extensible ? extensible.ToStandardWaveFormat() : mix;
            if (format.Encoding != WaveFormatEncoding.IeeeFloat || format.BitsPerSample != 32 || format.Channels < 1)
            {
                _device.Dispose();
                _device = null;
                Faulted?.Invoke($"不支持的采集格式 {mix}");
                return false;
            }

            SourceSampleRate = format.SampleRate;
            SourceChannels = format.Channels;
            _previous = new float[Channels];
            _position = 0;

            var capture = StartCapture(_device, eventSync: true) ?? StartCapture(_device, eventSync: false);
            if (capture == null)
            {
                Faulted?.Invoke("无法启动系统声音回环采集");
                return false;
            }

            _capture = capture;
            _running = true;
            return true;
        }
        catch (Exception ex)
        {
            _running = false;
            _capture = null;
            Faulted?.Invoke(ex.Message);
            return false;
        }
    }

    private WasapiCapture? StartCapture(MMDevice device, bool eventSync)
    {
        var capture = new LowLatencyLoopbackCapture(device, eventSync, 20);
        capture.DataAvailable += OnDataAvailable;
        capture.RecordingStopped += OnRecordingStopped;
        try
        {
            capture.StartRecording();
            return capture;
        }
        catch
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            capture.Dispose();
            return null;
        }
    }

    private sealed class LowLatencyLoopbackCapture : WasapiCapture
    {
        public LowLatencyLoopbackCapture(MMDevice device, bool eventSync, int bufferMs)
            : base(device, eventSync, bufferMs)
        {
            var mix = device.AudioClient.MixFormat;
            WaveFormat = mix is WaveFormatExtensible extensible ? extensible.ToStandardWaveFormat() : mix;
        }

        protected override AudioClientStreamFlags GetAudioClientStreamFlags()
            => base.GetAudioClientStreamFlags() | AudioClientStreamFlags.Loopback;
    }

    public void Stop()
    {
        _running = false;
        var capture = _capture;
        _capture = null;
        if (capture != null)
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            try
            {
                capture.StopRecording();
            }
            catch
            {
            }

            capture.Dispose();
        }

        var device = _device;
        _device = null;
        if (device != null)
        {
            try
            {
                device.Dispose();
            }
            catch
            {
            }
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs args)
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        Faulted?.Invoke(args.Exception == null ? "系统声音采集已停止" : args.Exception.Message);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs args)
    {
        var capture = _capture;
        if (!_running || capture == null || args.BytesRecorded < 4)
        {
            return;
        }

        var format = capture.WaveFormat;
        var channels = format.Channels;
        var frames = args.BytesRecorded / (4 * channels);
        if (frames <= 0)
        {
            return;
        }

        if (_floats.Length < frames * channels)
        {
            _floats = new float[frames * channels];
        }

        Buffer.BlockCopy(args.Buffer, 0, _floats, 0, frames * channels * 4);

        short[] pcm;
        int count;
        lock (_gate)
        {
            if (_stereo.Length < frames * Channels)
            {
                _stereo = new float[frames * Channels];
            }

            for (var i = 0; i < frames; i++)
            {
                var left = _floats[i * channels];
                _stereo[i * 2] = left;
                _stereo[i * 2 + 1] = channels == 1 ? left : _floats[i * channels + 1];
            }

            (pcm, count) = Convert(_stereo, frames, format.SampleRate);
        }

        if (count > 0)
        {
            SamplesReady?.Invoke(pcm, count);
        }
    }

    private (short[] Pcm, int Frames) Convert(float[] stereo, int frames, int sourceRate)
    {
        if (sourceRate == SampleRate)
        {
            if (_pcm.Length < frames * Channels)
            {
                _pcm = new short[frames * Channels];
            }

            for (var i = 0; i < frames * Channels; i++)
            {
                _pcm[i] = ToPcm16(stereo[i]);
            }

            _previous[0] = stereo[(frames - 1) * 2];
            _previous[1] = stereo[(frames - 1) * 2 + 1];
            _position = 0;
            return (_pcm, frames);
        }

        var step = sourceRate / (double)SampleRate;
        var capacity = (int)(frames / step) + 4;
        if (_pcm.Length < capacity * Channels)
        {
            _pcm = new short[capacity * Channels];
        }

        var position = Math.Max(0, _position);
        var count = 0;
        while (position + 1 <= frames && count < capacity)
        {
            var index = (int)position;
            var fraction = position - index;
            var left0 = index == 0 ? _previous[0] : stereo[(index - 1) * 2];
            var right0 = index == 0 ? _previous[1] : stereo[(index - 1) * 2 + 1];
            var left1 = stereo[index * 2];
            var right1 = stereo[index * 2 + 1];
            _pcm[count * 2] = ToPcm16(left0 + (left1 - left0) * (float)fraction);
            _pcm[count * 2 + 1] = ToPcm16(right0 + (right1 - right0) * (float)fraction);
            count++;
            position += step;
        }

        _previous[0] = stereo[(frames - 1) * 2];
        _previous[1] = stereo[(frames - 1) * 2 + 1];
        _position = position - frames;
        return (_pcm, count);
    }

    private static short ToPcm16(float value)
    {
        var scaled = value * 32767f;
        if (scaled > 32767f)
        {
            scaled = 32767f;
        }
        else if (scaled < -32768f)
        {
            scaled = -32768f;
        }

        return (short)scaled;
    }

    public void Dispose()
    {
        Stop();
        _floats = Array.Empty<float>();
        _stereo = Array.Empty<float>();
        _pcm = Array.Empty<short>();
    }
}
