using System;
using System.Runtime.InteropServices;

namespace GlassLink.Core.Media;

internal static class TimerResolution
{
    private static readonly object Gate = new();
    private static int _count;

    public static void Acquire()
    {
        lock (Gate)
        {
            if (_count++ == 0)
            {
                timeBeginPeriod(1);
            }
        }
    }

    public static void Release()
    {
        lock (Gate)
        {
            if (_count > 0 && --_count == 0)
            {
                timeEndPeriod(1);
            }
        }
    }

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern uint timeEndPeriod(uint period);
}
