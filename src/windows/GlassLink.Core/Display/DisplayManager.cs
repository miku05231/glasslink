using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Vortice.DXGI;

namespace GlassLink.Core.Display;

public readonly record struct MonitorRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

public sealed class MonitorInfo
{
    public required IntPtr Handle { get; init; }
    public required string GdiDeviceName { get; init; }
    public required string Description { get; init; }
    public required string DeviceId { get; init; }
    public required MonitorRect Rect { get; init; }
    public required bool IsPrimary { get; init; }

    public bool IsVirtualParsec =>
        DeviceId.Contains("PSCCDD0", StringComparison.OrdinalIgnoreCase) ||
        Description.Contains("ParsecVDA", StringComparison.OrdinalIgnoreCase) ||
        DeviceId.Contains("ParsecVDA", StringComparison.OrdinalIgnoreCase);

    public bool IsVirtualDisplayDriver =>
        Description.Contains("Virtual Display", StringComparison.OrdinalIgnoreCase) ||
        DeviceId.Contains("MttVDD", StringComparison.OrdinalIgnoreCase) ||
        DeviceId.Contains("VDD", StringComparison.OrdinalIgnoreCase);

    public bool IsVirtual => IsVirtualParsec || IsVirtualDisplayDriver;

    public override string ToString() => $"{GdiDeviceName} {Rect.Width}x{Rect.Height} @({Rect.Left},{Rect.Top}) {Description}";
}

public static class DisplayManager
{
    public static IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var results = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref Rect rect, IntPtr _) =>
        {
            var info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfo(hMonitor, ref info))
            {
                return true;
            }

            var display = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
            var description = string.Empty;
            var deviceId = string.Empty;
            if (EnumDisplayDevices(info.szDevice, 0, ref display, 0))
            {
                description = display.DeviceString.TrimEnd('\0');
                deviceId = display.DeviceID.TrimEnd('\0');
            }

            results.Add(new MonitorInfo
            {
                Handle = hMonitor,
                GdiDeviceName = info.szDevice.TrimEnd('\0'),
                Description = description,
                DeviceId = deviceId,
                Rect = new MonitorRect(info.rcMonitor.Left, info.rcMonitor.Top,
                    info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top),
                IsPrimary = (info.dwFlags & 1) != 0
            });
            return true;
        }, IntPtr.Zero);

        return results;
    }

    public static MonitorInfo? FindParsecMonitor()
        => GetMonitors().FirstOrDefault(m => m.IsVirtualParsec);

    public static MonitorInfo? FindVirtualMonitor()
        => GetMonitors().FirstOrDefault(m => m.IsVirtual);

    public static MonitorInfo? WaitForVirtualMonitor(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var monitor = FindVirtualMonitor();
            if (monitor != null)
            {
                return monitor;
            }

            System.Threading.Thread.Sleep(200);
        }

        return null;
    }

    public static MonitorInfo? WaitForParsecMonitor(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var monitor = FindParsecMonitor();
            if (monitor != null)
            {
                return monitor;
            }

            System.Threading.Thread.Sleep(200);
        }

        return null;
    }

    public static bool SetMode(string gdiDeviceName, int width, int height, int refreshHz)
    {
        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        mode.dmFields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency | DmBitsPerPel;
        mode.dmPelsWidth = (uint)width;
        mode.dmPelsHeight = (uint)height;
        mode.dmDisplayFrequency = (uint)refreshHz;
        mode.dmBitsPerPel = 32;

        var result = ChangeDisplaySettingsEx(gdiDeviceName, ref mode, IntPtr.Zero, 0, IntPtr.Zero);
        return result == 0;
    }

    public static (int Width, int Height, int Hz) GetCurrentMode(string gdiDeviceName)
    {
        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        if (EnumDisplaySettings(gdiDeviceName, 0xFFFFFFFF, ref mode))
        {
            return ((int)mode.dmPelsWidth, (int)mode.dmPelsHeight, (int)mode.dmDisplayFrequency);
        }

        return (0, 0, 0);
    }

    public static IReadOnlyList<(int Width, int Height, int Hz)> GetModes(string gdiDeviceName)
    {
        var modes = new List<(int, int, int)>();
        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        for (uint index = 0; EnumDisplaySettings(gdiDeviceName, index, ref mode); index++)
        {
            if (mode.dmBitsPerPel == 32 && mode.dmPelsWidth >= 1280)
            {
                var entry = ((int)mode.dmPelsWidth, (int)mode.dmPelsHeight, (int)mode.dmDisplayFrequency);
                if (!modes.Contains(entry))
                {
                    modes.Add(entry);
                }
            }
        }

        return modes;
    }

    public static int GetDxgiOutputIndex(string gdiDeviceName)
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            var globalIndex = 0;
            for (uint adapterIndex = 0; ; adapterIndex++)
            {
                if (factory.EnumAdapters1(adapterIndex, out var adapter).Failure || adapter == null)
                {
                    break;
                }

                using (adapter)
                {
                    for (uint outputIndex = 0; ; outputIndex++)
                    {
                        if (adapter.EnumOutputs(outputIndex, out var output).Failure || output == null)
                        {
                            break;
                        }

                        using (output)
                        {
                            if (string.Equals(output.Description.DeviceName, gdiDeviceName, StringComparison.OrdinalIgnoreCase))
                            {
                                return globalIndex;
                            }

                            globalIndex++;
                        }
                    }
                }
            }
        }
        catch
        {
            // fall through
        }

        return -1;
    }

    public static MonitorRect GetVirtualDesktop()
    {
        var x = GetSystemMetrics(SmXVirtualScreen);
        var y = GetSystemMetrics(SmYVirtualScreen);
        var w = GetSystemMetrics(SmCxVirtualScreen);
        var h = GetSystemMetrics(SmCyVirtualScreen);
        return new MonitorRect(x, y, w, h);
    }

    private const uint DmBitsPerPel = 0x00040000;
    private const uint DmPelsWidth = 0x00080000;
    private const uint DmPelsHeight = 0x00100000;
    private const uint DmDisplayFrequency = 0x00400000;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Rect lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint devNum, ref DisplayDevice displayDevice, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string deviceName, ref DevMode devMode, IntPtr hwnd, int flags, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, uint modeNum, ref DevMode devMode);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
