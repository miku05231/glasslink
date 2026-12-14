using System;
using System.IO;
using Concentus;
using Concentus.Enums;
using Concentus.Structs;

namespace GlassLink.Core.Media;

public static class AudioFormat
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    public const int FrameMilliseconds = 20;
    public const int FrameSamples = SampleRate / 1000 * FrameMilliseconds;
    public const int BytesPerFrame = FrameSamples * Channels * 2;
    public const int MaxPacketBytes = 1275;
}

public sealed class OpusAudioEncoder : IDisposable
{
    private readonly OpusEncoder _encoder;
    private readonly byte[] _packet = new byte[AudioFormat.MaxPacketBytes + 1];

    public OpusAudioEncoder(int bitrateKbps = 72)
    {
        BitrateKbps = Math.Clamp(bitrateKbps, 32, 160);
        _encoder = (OpusEncoder)OpusCodecFactory.CreateEncoder(AudioFormat.SampleRate, AudioFormat.Channels, OpusApplication.OPUS_APPLICATION_AUDIO, TextWriter.Null);
        _encoder.Bitrate = BitrateKbps * 1000;
        _encoder.Complexity = 5;
        _encoder.UseVBR = true;
        _encoder.SignalType = OpusSignal.OPUS_SIGNAL_MUSIC;
    }

    public int BitrateKbps { get; }

    public byte[] Encode(ReadOnlySpan<short> pcm, int frames)
    {
        if (frames != AudioFormat.FrameSamples)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), "opus frame must be 20 ms");
        }

        var length = _encoder.Encode(pcm, frames, _packet, _packet.Length);
        if (length <= 0)
        {
            throw new InvalidOperationException("opus encode failed: " + length);
        }

        var result = new byte[length];
        Array.Copy(_packet, result, length);
        return result;
    }

    public void Dispose() => _encoder.Dispose();
}

public sealed class OpusAudioDecoder : IDisposable
{
    private readonly OpusDecoder _decoder =
        (OpusDecoder)OpusCodecFactory.CreateDecoder(AudioFormat.SampleRate, AudioFormat.Channels, TextWriter.Null);

    public int Decode(ReadOnlySpan<byte> packet, Span<short> pcm)
        => _decoder.Decode(packet, pcm, AudioFormat.FrameSamples, false);

    public void Reset() => _decoder.ResetState();

    public void Dispose() => _decoder.Dispose();
}
