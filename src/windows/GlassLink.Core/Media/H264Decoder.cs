using System;
using FFmpeg.AutoGen;

namespace GlassLink.Core.Media;

public sealed class DecodedFrame
{
    public byte[] Bgra { get; init; } = Array.Empty<byte>();
    public int Width { get; init; }
    public int Height { get; init; }
    public int Stride { get; init; }
    public long PtsUs { get; init; }
}

public sealed unsafe class H264Decoder : IDisposable
{
    private AVCodecContext* _ctx;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private SwsContext* _sws;
    private byte* _bgraBuffer;
    private int _bufferSize;
    private int _srcWidth;
    private int _srcHeight;
    private AVPixelFormat _srcFormat;
    private readonly byte[][] _buffers = new byte[2][];
    private int _bufferIndex;
    private bool _seenKeyFrame;
    private int _consecutiveErrors;
    private volatile int _requestedWidth;
    private volatile int _requestedHeight;
    private int _outWidth;
    private int _outHeight;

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

    public void SetOutputSize(int width, int height)
    {
        _requestedWidth = width > 0 ? width & ~1 : 0;
        _requestedHeight = height > 0 ? height & ~1 : 0;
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

        var width = _frame->width;
        var height = _frame->height;
        var format = (AVPixelFormat)_frame->format;
        var outWidth = _requestedWidth > 0 ? _requestedWidth : width;
        var outHeight = _requestedHeight > 0 ? _requestedHeight : height;

        if (_sws == null || width != _srcWidth || height != _srcHeight || format != _srcFormat ||
            outWidth != _outWidth || outHeight != _outHeight)
        {
            RecreateScaler(width, height, format, outWidth, outHeight);
        }

        var dstData = new byte*[4];
        dstData[0] = _bgraBuffer;
        var dstStride = new[] { outWidth * 4, 0, 0, 0 };
        ffmpeg.sws_scale(_sws, _frame->data, _frame->linesize, 0, height, dstData, dstStride);

        var stride = outWidth * 4;
        var length = stride * outHeight;
        var slot = _bufferIndex;
        _bufferIndex ^= 1;
        var data = _buffers[slot];
        if (data == null || data.Length != length)
        {
            data = new byte[length];
            _buffers[slot] = data;
        }

        System.Runtime.InteropServices.Marshal.Copy((IntPtr)_bgraBuffer, data, 0, data.Length);

        var result = new DecodedFrame
        {
            Bgra = data,
            Width = outWidth,
            Height = outHeight,
            Stride = stride,
            PtsUs = _frame->pts
        };

        ffmpeg.av_frame_unref(_frame);
        return result;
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

    private void RecreateScaler(int width, int height, AVPixelFormat format, int outWidth, int outHeight)
    {
        if (_sws != null)
        {
            ffmpeg.sws_freeContext(_sws);
            _sws = null;
        }

        if (_bgraBuffer != null)
        {
            ffmpeg.av_free(_bgraBuffer);
            _bgraBuffer = null;
        }

        _sws = ffmpeg.sws_getContext(
            width, height, format,
            outWidth, outHeight, AVPixelFormat.AV_PIX_FMT_BGRA,
            2, null, null, null);

        if (_sws == null)
        {
            throw new InvalidOperationException("sws_getContext failed");
        }

        _bufferSize = ffmpeg.av_image_get_buffer_size(AVPixelFormat.AV_PIX_FMT_BGRA, outWidth, outHeight, 1);
        _bgraBuffer = (byte*)ffmpeg.av_malloc((ulong)_bufferSize);
        _srcWidth = width;
        _srcHeight = height;
        _srcFormat = format;
        _outWidth = outWidth;
        _outHeight = outHeight;
    }

    public void Dispose()
    {
        if (_sws != null)
        {
            ffmpeg.sws_freeContext(_sws);
            _sws = null;
        }

        if (_bgraBuffer != null)
        {
            ffmpeg.av_free(_bgraBuffer);
            _bgraBuffer = null;
        }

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
