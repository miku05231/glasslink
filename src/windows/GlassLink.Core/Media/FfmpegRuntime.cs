using System;
using System.IO;
using FFmpeg.AutoGen;

namespace GlassLink.Core.Media;

public static class FfmpegRuntime
{
    private static readonly object Gate = new();
    private static bool _initialized;

    public static void Init()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            var env = Environment.GetEnvironmentVariable("GLASSLINK_FFMPEG");
            var candidate = !string.IsNullOrWhiteSpace(env)
                ? env!
                : Path.Combine(AppContext.BaseDirectory, "ffmpeg");

            if (Directory.Exists(candidate))
            {
                ffmpeg.RootPath = candidate;
            }

            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_WARNING);
            _initialized = true;
        }
    }

    public static string DescribeError(int code)
    {
        var buffer = new byte[1024];
        unsafe
        {
            fixed (byte* p = buffer)
            {
                ffmpeg.av_strerror(code, p, (ulong)buffer.Length);
                return System.Text.Encoding.UTF8.GetString(buffer).TrimEnd('\0');
            }
        }
    }

    public static void ThrowIfError(int code, string what)
    {
        if (code < 0)
        {
            throw new InvalidOperationException($"{what} failed: {code} ({DescribeError(code)})");
        }
    }
}
