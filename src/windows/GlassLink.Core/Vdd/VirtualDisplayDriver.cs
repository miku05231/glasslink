using System;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace GlassLink.Core.Vdd;

/// <summary>
/// Virtual Display Driver (MIT, github.com/VirtualDrivers/Virtual-Display-Driver).
/// The driver listens on \\.\pipe\MTTVirtualDisplayPipe and takes UTF-16LE text commands;
/// displays are added and removed with SETDISPLAYCOUNT.
/// </summary>
public static class VirtualDisplayDriver
{
    public const string PipeName = "MTTVirtualDisplayPipe";
    public const string HardwareId = @"Root\MttVDD";
    public const string DisplayName = "Virtual Display Driver";
    public const string SettingsDirectory = @"C:\VirtualDisplayDriver";
    public const string SettingsFileName = "vdd_settings.xml";
    private const string PipePath = @"\\.\pipe\" + PipeName;

    public static bool IsInstalled()
    {
        try
        {
            return WaitNamedPipe(PipePath, 0);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetDisplayCount(int count)
    {
        count = Math.Clamp(count, 0, 16);
        return Send($"SETDISPLAYCOUNT {count}", 4000);
    }

    public static bool Ping() => Send("PING", 1500);

    public static bool Send(string command, int timeoutMs = 4000)
    {
        if (command.Length > 127)
        {
            return false;
        }

        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            pipe.Connect(Math.Min(timeoutMs, 2000));
            var bytes = Encoding.Unicode.GetBytes(command);
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WaitNamedPipe(string name, uint timeout);
}
