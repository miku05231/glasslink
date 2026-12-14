using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Threading;
using GlassLink.Core.Display;
using GlassLink.Core.Net;
using GlassLink.Core.Vdd;

namespace GlassLink.Services;

public sealed class AppState : IDisposable
{
    private readonly object _gate = new();
    private static readonly HashSet<string> LocalAddresses = BuildLocalAddresses();
    private VirtualDisplaySession? _virtualDisplay;
    private bool _disposed;

    public AppState()
    {
        Host.StatusChanged += message =>
        {
            lock (_gate)
            {
                Status = message;
            }

            Changed?.Invoke();
        };
        Host.Faulted += message =>
        {
            lock (_gate)
            {
                LastError = message;
            }

            Changed?.Invoke();
        };
        Host.AudioLog += message => Program.Log("host " + message);
        Discovery.HostFound += host =>
        {
            if (LocalAddresses.Contains(host.Address) || string.Equals(host.Name, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            lock (_gate)
            {
                var existing = DiscoveredHosts.FirstOrDefault(h => h.Address == host.Address && h.Port == host.Port);
                if (existing != null)
                {
                    DiscoveredHosts.Remove(existing);
                }

                DiscoveredHosts.Add(host);
                while (DiscoveredHosts.Count > 12)
                {
                    DiscoveredHosts.RemoveAt(0);
                }
            }

            Changed?.Invoke();
        };
    }

    public HostServer Host { get; } = new();
    public DiscoveryService Discovery { get; } = new();
    public ObservableCollection<DiscoveredHost> DiscoveredHosts { get; } = new();
    public string Status { get; private set; } = "就绪";
    public string? LastError { get; private set; }
    public bool IsHosting => Host.IsStreaming;
    public bool HasVirtualDisplay => _virtualDisplay != null;
    public bool AudioEnabled => Host.AudioEnabled;
    public string Pin => Host.Pin;
    public int Clients => Host.ClientCount;

    public event Action? Changed;

    private static HashSet<string> BuildLocalAddresses()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var address in Dns.GetHostAddresses(Dns.GetHostName()))
            {
                if (address.AddressFamily == AddressFamily.InterNetwork)
                {
                    set.Add(address.ToString());
                }
            }
        }
        catch
        {
        }

        set.Add("127.0.0.1");
        return set;
    }

    public void Initialize()
    {
        Discovery.StartClient();
    }

    public bool StartHosting(bool virtualDisplay, int fps, out string message)
    {
        message = string.Empty;
        try
        {
            MonitorInfo? monitor;
            if (virtualDisplay)
            {
                StopHosting();
                _virtualDisplay = VirtualDisplaySession.TryStart(out var error);
                if (_virtualDisplay == null)
                {
                    message = error;
                    return false;
                }

                monitor = _virtualDisplay.WaitForMonitor(TimeSpan.FromSeconds(8));
                if (monitor == null)
                {
                    message = "虚拟显示器未出现在系统中";
                    StopHosting();
                    return false;
                }

                fps = fps >= 120 ? 144 : 60;
                if (!DisplayManager.SetMode(monitor.GdiDeviceName, 2560, 1080, fps))
                {
                    fps = 60;
                    DisplayManager.SetMode(monitor.GdiDeviceName, 2560, 1080, 60);
                }

                Thread.Sleep(900);
                monitor = DisplayManager.FindParsecMonitor() ?? monitor;
            }
            else
            {
                monitor = DisplayManager.GetMonitors().FirstOrDefault(m => !m.IsVirtualParsec);
                if (monitor == null)
                {
                    message = "没有可用显示器";
                    return false;
                }
            }

            if (!Host.IsRunning)
            {
                Host.Start(45833);
            }

            Host.Name = Environment.MachineName;
            var bitrate = fps >= 120 ? 35000 : 18000;
            Host.StartStream(monitor, monitor.Rect.Width, monitor.Rect.Height, fps, bitrate);

            Discovery.Stop();
            Discovery.StartHost(Environment.MachineName, 45833);

            Status = $"正在串流 {monitor.Rect.Width}×{monitor.Rect.Height}@{fps}";
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            LastError = ex.ToString();
            Changed?.Invoke();
            return false;
        }
    }

    public void StopHosting()
    {
        Host.StopStream();
        Host.Stop();
        _virtualDisplay?.Dispose();
        _virtualDisplay = null;
        try
        {
            Discovery.Stop();
            Discovery.StartClient();
        }
        catch
        {
        }

        Status = "已停止共享";
        Changed?.Invoke();
    }

    public bool SetAudio(bool enabled, out string message)
    {
        message = string.Empty;
        if (enabled && !Host.IsStreaming)
        {
            message = "请先开始共享画面";
            return false;
        }

        if (Host.SetAudioEnabled(enabled))
        {
            return true;
        }

        message = "没有可用的系统声音输出设备";
        return false;
    }

    public string DriverStatus()
    {
        try
        {
            using var device = ParsecVdd.Open();
            if (device != null)
            {
                return "Parsec 虚拟显示驱动就绪";
            }
        }
        catch
        {
        }

        return "未检测到 Parsec 虚拟显示驱动";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopHosting();
        Host.Dispose();
        Discovery.Dispose();
    }
}
