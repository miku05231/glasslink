using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using FFmpeg.AutoGen;

namespace GlassLink.Core.Media;

public readonly record struct EncodedFrame(byte[] Data, bool KeyFrame, long PtsUs, int Width, int Height);

public sealed class ScreenEncoder : IDisposable
{
    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _running;
    private volatile bool _forceKeyFrame;
    private int _outputIndex;
    private int _fps;
    private int _width;
    private int _height;
    private int _bitrateKbps;
    private string? _encoderName;
    private long _encodedFrames;
    private DdaFrameCapture? _capture;

    public event Action<EncodedFrame>? FrameReady;
    public event Action<string>? Faulted;
    public event Action<string>? Log;

    public string EncoderName => _encoderName ?? "unknown";
    public long EncodedFrames => Interlocked.Read(ref _encodedFrames);
    public int Width => _width;
    public int Height => _height;

    public bool IsRunning => _running;

    public void Start(int outputIndex, int width, int height, int fps, int bitrateKbps)
    {
        Stop();
        FfmpegRuntime.Init();

        _outputIndex = outputIndex;
        _width = MakeEven(width);
        _height = MakeEven(height);
        _fps = Math.Clamp(fps, 10, 240);
        _bitrateKbps = Math.Clamp(bitrateKbps, 1000, 80000);
        _running = true;
        _forceKeyFrame = true;

        try
        {
            _capture = new DdaFrameCapture(_outputIndex);
            Log?.Invoke($"capture native DDA {_capture.Width}x{_capture.Height}");
        }
        catch (Exception ex)
        {
            _capture = null;
            Log?.Invoke("capture native DDA unavailable: " + ex.Message);
        }

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "GlassLink.Encoder",
            Priority = ThreadPriority.Highest
        };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        var thread = _thread;
        _thread = null;
        if (thread != null && thread.IsAlive)
        {
            thread.Join(1500);
        }

        var capture = _capture;
        _capture = null;
        try
        {
            capture?.Dispose();
        }
        catch
        {
        }
    }

    public void RequestKeyFrame() => _forceKeyFrame = true;

    public void UpdateBitrate(int kbps)
    {
        _bitrateKbps = Math.Clamp(kbps, 1000, 80000);
    }

    private unsafe void Run()
    {
        var capture = _capture;
        if (capture != null)
        {
            RunNative(capture);
            return;
        }

        RunFilterGraph();
    }

    private unsafe void RunNative(DdaFrameCapture capture)
    {
        AVCodecContext* codecCtx = null;
        AVFrame* frame = null;
        AVPacket* packet = null;
        SwsContext* sws = null;
        var frameIndex = 0L;
        var stopwatch = Stopwatch.StartNew();
        TimerResolution.Acquire();

        try
        {
            var codec = FindEncoder(out var encoderName);
            _encoderName = encoderName;
            var directBgra = encoderName == "h264_nvenc" && capture.Width == _width && capture.Height == _height;

            if (!directBgra)
            {
                sws = ffmpeg.sws_getContext(
                    capture.Width, capture.Height, AVPixelFormat.AV_PIX_FMT_BGRA,
                    _width, _height, AVPixelFormat.AV_PIX_FMT_NV12,
                    (int)SwsFlags.SWS_FAST_BILINEAR, null, null, null);
                if (sws == null)
                {
                    throw new InvalidOperationException("sws_getContext failed");
                }
            }

            codecCtx = ffmpeg.avcodec_alloc_context3(codec);
            codecCtx->width = _width;
            codecCtx->height = _height;
            codecCtx->time_base = new AVRational { num = 1, den = _fps };
            codecCtx->framerate = new AVRational { num = _fps, den = 1 };
            codecCtx->pix_fmt = directBgra ? AVPixelFormat.AV_PIX_FMT_BGRA : AVPixelFormat.AV_PIX_FMT_NV12;
            codecCtx->bit_rate = _bitrateKbps * 1000L;
            codecCtx->gop_size = _fps;
            codecCtx->max_b_frames = 0;
            codecCtx->flags |= ffmpeg.AV_CODEC_FLAG_LOW_DELAY;
            ApplyEncoderOptions(codecCtx, encoderName);

            FfmpegRuntime.ThrowIfError(ffmpeg.avcodec_open2(codecCtx, codec, null), "avcodec_open2");

            frame = ffmpeg.av_frame_alloc();
            packet = ffmpeg.av_packet_alloc();
            if (frame == null || packet == null)
            {
                throw new InvalidOperationException("frame/packet allocation failed");
            }

            frame->format = directBgra ? (int)AVPixelFormat.AV_PIX_FMT_BGRA : (int)AVPixelFormat.AV_PIX_FMT_NV12;
            frame->width = capture.Width;
            frame->height = capture.Height;
            if (!directBgra)
            {
                FfmpegRuntime.ThrowIfError(ffmpeg.av_frame_get_buffer(frame, 32), "av_frame_get_buffer");
            }

            Log?.Invoke($"native mode={(directBgra ? "bgra->nvenc" : "sws-nv12")} {capture.Width}x{capture.Height}");
            var interval = 1.0 / _fps;
            var nextTick = 0.0;

            while (_running)
            {
                if (nextTick > 0)
                {
                    var wait = (nextTick - stopwatch.Elapsed.TotalSeconds) * 1000.0;
                    if (wait > 5.0)
                    {
                        Thread.Sleep((int)(wait - 2.0));
                    }

                    while (_running && stopwatch.Elapsed.TotalSeconds < nextTick)
                    {
                        Thread.SpinWait(160);
                    }
                }

                if (!_running)
                {
                    break;
                }

                var pointer = capture.AcquireLatest();
                if (pointer == IntPtr.Zero)
                {
                    nextTick = 0;
                    Thread.Sleep(1);
                    continue;
                }

                if (directBgra)
                {
                    frame->data[0] = (byte*)pointer;
                    frame->linesize[0] = capture.Stride;
                }
                else
                {
                    FfmpegRuntime.ThrowIfError(ffmpeg.av_frame_make_writable(frame), "av_frame_make_writable");
                    var srcData = new byte*[4];
                    srcData[0] = (byte*)pointer;
                    var srcStride = new[] { capture.Stride, 0, 0, 0 };
                    ffmpeg.sws_scale(sws, srcData, srcStride, 0, capture.Height, frame->data, frame->linesize);
                }

                var pts = frameIndex++;
                frame->pts = pts;
                if (_forceKeyFrame)
                {
                    frame->pict_type = AVPictureType.AV_PICTURE_TYPE_I;
                    _forceKeyFrame = false;
                }
                else
                {
                    frame->pict_type = AVPictureType.AV_PICTURE_TYPE_NONE;
                }

                var ret = ffmpeg.avcodec_send_frame(codecCtx, frame);
                if (ret < 0 && ret != ffmpeg.AVERROR(ffmpeg.EAGAIN))
                {
                    FfmpegRuntime.ThrowIfError(ret, "avcodec_send_frame");
                }

                DrainPackets(codecCtx, packet, pts);

                var now = stopwatch.Elapsed.TotalSeconds;
                nextTick = nextTick <= 0 ? now + interval : nextTick + interval;
                if (nextTick < now)
                {
                    nextTick = now;
                }
            }

            if (codecCtx != null)
            {
                ffmpeg.avcodec_send_frame(codecCtx, null);
                DrainPackets(codecCtx, packet, frameIndex);
            }
        }
        catch (Exception ex)
        {
            if (_running)
            {
                Faulted?.Invoke(ex.ToString());
            }
        }
        finally
        {
            TimerResolution.Release();
            _running = false;

            if (sws != null)
            {
                ffmpeg.sws_freeContext(sws);
            }

            if (packet != null)
            {
                ffmpeg.av_packet_free(&packet);
            }

            if (frame != null)
            {
                ffmpeg.av_frame_free(&frame);
            }

            if (codecCtx != null)
            {
                ffmpeg.avcodec_free_context(&codecCtx);
            }
        }
    }

    private unsafe void RunFilterGraph()
    {
        AVFilterGraph* graph = null;
        AVFilterContext* src = null;
        AVFilterContext* sink = null;
        AVCodecContext* codecCtx = null;
        AVFrame* frame = null;
        AVPacket* packet = null;
        var frameIndex = 0L;
        var sw = Stopwatch.StartNew();
        TimerResolution.Acquire();

        try
        {
            var codec = FindEncoder(out var encoderName);
            _encoderName = encoderName;

            graph = ffmpeg.avfilter_graph_alloc();
            if (graph == null)
            {
                throw new InvalidOperationException("avfilter_graph_alloc failed");
            }

            var args = $"output_idx={_outputIndex}:framerate={_fps}:draw_mouse=1";
            FfmpegRuntime.ThrowIfError(
                ffmpeg.avfilter_graph_create_filter(&src, ffmpeg.avfilter_get_by_name("ddagrab"), "src", args, null, graph),
                "ddagrab");

            FfmpegRuntime.ThrowIfError(
                ffmpeg.avfilter_graph_create_filter(&sink, ffmpeg.avfilter_get_by_name("buffersink"), "sink", null, null, graph),
                "buffersink");

            var chain = $"hwdownload,format=bgra,scale={_width}:{_height}:flags=fast_bilinear,format=nv12";

            var inputs = ffmpeg.avfilter_inout_alloc();
            var outputs = ffmpeg.avfilter_inout_alloc();
            inputs->name = ffmpeg.av_strdup("out");
            inputs->filter_ctx = sink;
            inputs->pad_idx = 0;
            inputs->next = null;
            outputs->name = ffmpeg.av_strdup("in");
            outputs->filter_ctx = src;
            outputs->pad_idx = 0;
            outputs->next = null;

            FfmpegRuntime.ThrowIfError(ffmpeg.avfilter_graph_parse_ptr(graph, chain, &inputs, &outputs, null), "filter parse");
            FfmpegRuntime.ThrowIfError(ffmpeg.avfilter_graph_config(graph, null), "filter config");

            codecCtx = ffmpeg.avcodec_alloc_context3(codec);
            codecCtx->width = _width;
            codecCtx->height = _height;
            codecCtx->time_base = new AVRational { num = 1, den = _fps };
            codecCtx->framerate = new AVRational { num = _fps, den = 1 };
            codecCtx->pix_fmt = AVPixelFormat.AV_PIX_FMT_NV12;
            codecCtx->bit_rate = _bitrateKbps * 1000L;
            codecCtx->gop_size = _fps;
            codecCtx->max_b_frames = 0;
            codecCtx->flags |= ffmpeg.AV_CODEC_FLAG_LOW_DELAY;

            ApplyEncoderOptions(codecCtx, encoderName);

            FfmpegRuntime.ThrowIfError(ffmpeg.avcodec_open2(codecCtx, codec, null), "avcodec_open2");

            frame = ffmpeg.av_frame_alloc();
            packet = ffmpeg.av_packet_alloc();
            if (frame == null || packet == null)
            {
                throw new InvalidOperationException("frame/packet allocation failed");
            }

            while (_running)
            {
                var ret = ffmpeg.av_buffersink_get_frame(sink, frame);
                if (ret < 0)
                {
                    if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN))
                    {
                        continue;
                    }

                    if (ret == ffmpeg.AVERROR_EOF)
                    {
                        break;
                    }

                    FfmpegRuntime.ThrowIfError(ret, "av_buffersink_get_frame");
                }

                frame->pts = frameIndex++;
                if (_forceKeyFrame)
                {
                    frame->pict_type = AVPictureType.AV_PICTURE_TYPE_I;
                    _forceKeyFrame = false;
                }
                else
                {
                    frame->pict_type = AVPictureType.AV_PICTURE_TYPE_NONE;
                }

                ret = ffmpeg.avcodec_send_frame(codecCtx, frame);
                ffmpeg.av_frame_unref(frame);

                if (ret < 0)
                {
                    if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN))
                    {
                        continue;
                    }

                    FfmpegRuntime.ThrowIfError(ret, "avcodec_send_frame");
                }

                DrainPackets(codecCtx, packet, frameIndex);
            }

            if (codecCtx != null)
            {
                ffmpeg.avcodec_send_frame(codecCtx, null);
                DrainPackets(codecCtx, packet, frameIndex);
            }
        }
        catch (Exception ex)
        {
            if (_running)
            {
                Faulted?.Invoke(ex.ToString());
            }
        }
        finally
        {
            TimerResolution.Release();
            _running = false;

            if (packet != null)
            {
                ffmpeg.av_packet_free(&packet);
            }

            if (frame != null)
            {
                ffmpeg.av_frame_free(&frame);
            }

            if (codecCtx != null)
            {
                ffmpeg.avcodec_free_context(&codecCtx);
            }

            if (graph != null)
            {
                ffmpeg.avfilter_graph_free(&graph);
            }
        }
    }

    private unsafe void DrainPackets(AVCodecContext* codecCtx, AVPacket* packet, long fallbackPts)
    {
        while (true)
        {
            var ret = ffmpeg.avcodec_receive_packet(codecCtx, packet);
            if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF)
            {
                return;
            }

            if (ret < 0)
            {
                FfmpegRuntime.ThrowIfError(ret, "avcodec_receive_packet");
            }

            var data = new byte[packet->size];
            System.Runtime.InteropServices.Marshal.Copy((IntPtr)packet->data, data, 0, packet->size);
            var key = (packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;
            var pts = packet->pts >= 0 ? packet->pts : fallbackPts;
            var ptsUs = pts * 1_000_000L / _fps;

            Interlocked.Increment(ref _encodedFrames);
            FrameReady?.Invoke(new EncodedFrame(data, key, ptsUs, _width, _height));
            ffmpeg.av_packet_unref(packet);
        }
    }

    private static unsafe AVCodec* FindEncoder(out string name)
    {
        foreach (var candidate in new[] { "h264_nvenc", "h264_qsv", "h264_amf", "h264_mf", "libx264" })
        {
            var codec = ffmpeg.avcodec_find_encoder_by_name(candidate);
            if (codec != null)
            {
                name = candidate;
                return codec;
            }
        }

        throw new InvalidOperationException("No H.264 encoder available in FFmpeg build");
    }

    private static unsafe void ApplyEncoderOptions(AVCodecContext* ctx, string encoder)
    {
        switch (encoder)
        {
            case "h264_nvenc":
                ffmpeg.av_opt_set(ctx->priv_data, "preset", "p1", 0);
                ffmpeg.av_opt_set(ctx->priv_data, "tune", "ull", 0);
                ffmpeg.av_opt_set(ctx->priv_data, "rc", "cbr", 0);
                ffmpeg.av_opt_set_int(ctx->priv_data, "zerolatency", 1, 0);
                ffmpeg.av_opt_set_int(ctx->priv_data, "delay", 0, 0);
                ffmpeg.av_opt_set(ctx->priv_data, "profile", "main", 0);
                break;
            case "h264_qsv":
                ffmpeg.av_opt_set(ctx->priv_data, "preset", "veryfast", 0);
                ffmpeg.av_opt_set_int(ctx->priv_data, "low_delay_brc", 1, 0);
                break;
            case "h264_amf":
                ffmpeg.av_opt_set(ctx->priv_data, "quality", "speed", 0);
                ffmpeg.av_opt_set_int(ctx->priv_data, "usage", 1, 0);
                break;
            case "h264_mf":
                ffmpeg.av_opt_set(ctx->priv_data, "scenario", "livestreaming", 0);
                break;
            default:
                ffmpeg.av_opt_set(ctx->priv_data, "preset", "ultrafast", 0);
                ffmpeg.av_opt_set(ctx->priv_data, "tune", "zerolatency", 0);
                ffmpeg.av_opt_set(ctx->priv_data, "x264-params", "rc-lookahead=0:sync-lookahead=0:sliced-threads=1", 0);
                break;
        }
    }

    private static int MakeEven(int value) => value % 2 == 0 ? value : value - 1;

    public void Dispose() => Stop();
}
