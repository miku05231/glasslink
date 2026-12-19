using System;
using FFmpeg.AutoGen;

namespace GlassLink.Core.Media;

public sealed class DecodedFrame
{
    public byte[] Y { get; init; } = Array.Empty<byte>();
    public byte[] U { get; init; } = Array.Empty<byte>();
    public byte[] V { get; init; } = Array.Empty<byte>();
    public int YStride { get; init; }
    public int UStride { get; init; }
    public int VStride { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public long PtsUs { get; init; }
}

public sealed unsafe class H264Decoder : IDisposable
{
    private AVCodecContext* _ctx;
    private AVPacket* _packet;
    private AVFrame* _frame;

    private readonly byte[][] _yBuffers = new byte[4][];
    private readonly byte[][] _uBuffers = new byte[4][];
    private readonly byte[][] _vBuffers = new byte[4][];
    private int _bufferIndex;
    private bool _seenKeyFrame;
    private int _consecutiveErrors;

    public H264Decoder()
    {
        FfmpegRuntime.Init();

        var codec = ffmpeg.avcodec_find_decoder(AVCodecID.AV_CODEC_ID_H264);
        if (codec == null)
        {
            throw new InvalidOperationException("H.264 decoder unavailable");
        }

        _ctx = ffmpeg.avcodec_alloc_context3(codec);
        _ctx->flags |= ffmpeg.AV_CODEC_FLAG_LOW_DELAY;
        _ctx->thread_count = 0;
        FfmpegRuntime.ThrowIfError(ffmpeg.avcodec_open2(_ctx, codec, null), "decoder open");

        _packet = ffmpeg.av_packet_alloc();
        _frame = ffmpeg.av_frame_alloc();
    }

    /// <summary>Output is always native video resolution; the GPU scaler handles any window size.</summary>
    public void SetOutputSize(int width, int height)
    {
    }

    public DecodedFrame? Decode(byte[] annexB, long ptsUs, bool keyFrame = false)
    {
        if (_ctx == null || _packet == null || _frame == null || annexB.Length == 0)
        {
            return null;
        }

        if (!keyFrame && !_seenKeyFrame)
        {
            return null;
        }

        if (keyFrame)
        {
            _seenKeyFrame = true;
            _consecutiveErrors = 0;
        }

        FfmpegRuntime.ThrowIfError(ffmpeg.av_new_packet(_packet, annexB.Length), "av_new_packet");
        System.Runtime.InteropServices.Marshal.Copy(annexB, 0, (IntPtr)_packet->data, annexB.Length);
        _packet->pts = ptsUs;

        var ret = ffmpeg.avcodec_send_packet(_ctx, _packet);
        ffmpeg.av_packet_unref(_packet);
        if (ret < 0)
        {
            if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_INVALIDDATA)
            {
                RecoverOnError();
                return null;
            }

            FfmpegRuntime.ThrowIfError(ret, "send_packet");
        }

        ret = ffmpeg.avcodec_receive_frame(_ctx, _frame);
        if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF)
        {
            return null;
        }

        if (ret == ffmpeg.AVERROR_INVALIDDATA)
        {
            RecoverOnError();
            return null;
        }

        FfmpegRuntime.ThrowIfError(ret, "receive_frame");
        _consecutiveErrors = 0;

        var format = (AVPixelFormat)_frame->format;
        if (format != AVPixelFormat.AV_PIX_FMT_YUV420P && format != AVPixelFormat.AV_PIX_FMT_YUVJ420P)
        {
            // NVENC emits yuv420p; ignore unexpected formats instead of stalling the stream.
            ffmpeg.av_frame_unref(_frame);
            return null;
        }

        var width = _frame->width;
        var height = _frame->height;
        var ySize = width * height;
        var uvWidth = width / 2;
        var uvHeight = height / 2;
        var uvSize = uvWidth * uvHeight;

        var slot = _bufferIndex;
        _bufferIndex = (_bufferIndex + 1) & 3;
        var y = Ensure(_yBuffers, slot, ySize);
        var u = Ensure(_uBuffers, slot, uvSize);
        var v = Ensure(_vBuffers, slot, uvSize);

        CopyPlane(y, _frame->data[0], _frame->linesize[0], width, height);
        CopyPlane(u, _frame->data[1], _frame->linesize[1], uvWidth, uvHeight);
        CopyPlane(v, _frame->data[2], _frame->linesize[2], uvWidth, uvHeight);

        var result = new DecodedFrame
        {
            Y = y,
            U = u,
            V = v,
            YStride = width,
            UStride = uvWidth,
            VStride = uvWidth,
            Width = width,
            Height = height,
            PtsUs = _frame->pts
        };

        ffmpeg.av_frame_unref(_frame);
        return result;
    }

    private static byte[] Ensure(byte[][] buffers, int slot, int length)
    {
        var data = buffers[slot];
        if (data == null || data.Length != length)
        {
            data = new byte[length];
            buffers[slot] = data;
        }

        return data;
    }

    private static void CopyPlane(byte[] destination, byte* source, int sourceStride, int width, int height)
    {
        if (source == null || width <= 0 || height <= 0)
        {
            return;
        }

        fixed (byte* dst = destination)
        {
            if (sourceStride == width)
            {
                Buffer.MemoryCopy(source, dst, (long)width * height, (long)width * height);
                return;
            }

            for (var row = 0; row < height; row++)
            {
                Buffer.MemoryCopy(source + (long)row * sourceStride, dst + (long)row * width, width, width);
            }
        }
    }

    private void RecoverOnError()
    {
        _consecutiveErrors++;
        if (_consecutiveErrors >= 8)
        {
            ffmpeg.avcodec_flush_buffers(_ctx);
            _consecutiveErrors = 0;
            _seenKeyFrame = false;
        }
    }

    public void Dispose()
    {
        if (_frame != null)
        {
            var frame = _frame;
            ffmpeg.av_frame_free(&frame);
            _frame = null;
        }

        if (_packet != null)
        {
            var packet = _packet;
            ffmpeg.av_packet_free(&packet);
            _packet = null;
        }

        if (_ctx != null)
        {
            var ctx = _ctx;
            ffmpeg.avcodec_free_context(&ctx);
            _ctx = null;
        }
    }
}
