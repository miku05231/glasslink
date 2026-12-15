using System;
using System.Threading;
using GlassLink.Core.Display;
using GlassLink.Core.Vdd;
using Microsoft.Win32.SafeHandles;

namespace GlassLink.Core.Display;

public sealed class VirtualDisplaySession : IDisposable
{
    private readonly SafeFileHandle? _device;
    private readonly int _index;
    private readonly Thread? _pingThread;
    private volatile bool _running = true;

    private VirtualDisplaySession(SafeFileHandle device, int index)
    {
        _device = device;
        _index = index;
        _pingThread = new Thread(PingLoop)
        {
            IsBackground = true,
            Name = "GlassLink.VddPing"
        };
        _pingThread.Start();
    }

    private VirtualDisplaySession()
    {
    }

    public int Index => _index;

    public bool IsParsec => _device != null;

    public string DriverName => IsParsec ? "Parsec" : VirtualDisplayDriver.DisplayName;

    public static bool AnyDriverInstalled
    {
        get
        {
            if (VirtualDisplayDriver.IsInstalled())
            {
                return true;
            }

            try
            {
                using var device = ParsecVdd.Open();
                return device != null;
            }
            catch
            {
                return false;
            }
        }
    }

    public static VirtualDisplaySession? TryStart(out string error)
    {
        error = string.Empty;

        if (VirtualDisplayDriver.IsInstalled())
        {
            if (!VirtualDisplayDriver.SetDisplayCount(1))
            {
                error = "Virtual Display Driver 无响应";
                return null;
            }

            return new VirtualDisplaySession();
        }

        var device = ParsecVdd.Open();
        if (device == null)
        {
            error = "未检测到虚拟显示驱动（可安装随应用附带的 Virtual Display Driver）";
            return null;
        }

        var index = ParsecVdd.Add(device);
        if (index < 0)
        {
            device.Dispose();
            error = "虚拟显示器创建失败，驱动返回错误";
            return null;
        }

        return new VirtualDisplaySession(device, index);
    }

    private void PingLoop()
    {
        while (_running)
        {
            try
            {
                if (_device != null)
                {
                    ParsecVdd.Ping(_device);
                }
            }
            catch
            {
                // ignore transient failures
            }

            Thread.Sleep(80);
        }
    }

    public MonitorInfo? WaitForMonitor(TimeSpan timeout) => DisplayManager.WaitForVirtualMonitor(timeout);

    public void Dispose()
    {
        if (IsParsec && _device != null)
        {
            try
            {
                ParsecVdd.Remove(_device, _index);
            }
            catch
            {
                // ignore
            }

            _running = false;
            _pingThread?.Join(500);
            _device.Dispose();
            return;
        }

        try
        {
            VirtualDisplayDriver.SetDisplayCount(0);
        }
        catch
        {
            // ignore
        }
    }
}
