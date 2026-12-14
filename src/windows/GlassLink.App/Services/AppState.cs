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
    private readonly AppSettings _settings;
    private VirtualDisplaySession? _virtualDisplay;
    private bool _disposed;

    public AppState()
    {
        _settings = SettingsStore.Load();
        Host.Trace += message => Program.Log("host: " + message);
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
    public bool IsListening => Host.IsRunning;
    public bool AllowRemoteControl => _settings.AllowRemoteControl;

    public string Theme => string.Equals(_settings.Theme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";

    public void SetTheme(string theme)
    {
        _settings.Theme = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
        SettingsStore.Save(_settings);
    }

    public IReadOnlyList<MonitorInfo> Displays => Host.Displays;
    public int SelectedDisplayIndex => Host.SelectedDisplayIndex;
    public bool HasVirtualDisplay => _virtualDisplay != null;
    public bool AudioEnabled => Host.AudioEnabled;
    public string Pin => Host.Pin;
    public int Clients => Host.ClientCount;
    public int Port { get; } = ResolvePort();

    private static int ResolvePort()
    {
        var raw = Environment.GetEnvironmentVariable("GLASSLINK_PORT");
        return int.TryParse(raw, out var port) && port > 1024 && port < 65536 ? port : 45833;
    }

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
        if (!_settings.AllowRemoteControl)
        {
            return;
        }

        var ok = StartListening(out var message);
        Program.Log(ok ? "auto listen started pin=" + Host.Pin : "auto listen failed: " + message);
        if (!ok)
        {
            lock (_gate)
            {
                LastError = message;
            }

            Changed?.Invoke();
        }
    }

    public bool SetAllowRemoteControl(bool enabled, out string message)
    {
        message = string.Empty;
        if (enabled)
        {
            if (!Host.IsStreaming && !StartListening(out message))
            {
                return false;
            }

            _settings.AllowRemoteControl = true;
            SettingsStore.Save(_settings);
            lock (_gate)
            {
                Status = "已开启远程控制";
            }

            Changed?.Invoke();
            return true;
        }

        _settings.AllowRemoteControl = false;
        SettingsStore.Save(_settings);
        StopHosting();
        lock (_gate)
        {
            Status = "已关闭远程控制";
        }

        Changed?.Invoke();
        return true;
    }

    private bool StartListening(out string message)
    {
        message = string.Empty;
        try
        {
            var monitors = DisplayManager.GetMonitors();
            var monitor = monitors.FirstOrDefault(m => m.IsPrimary)
                ?? monitors.FirstOrDefault(m => !m.IsVirtualParsec)
                ?? monitors.FirstOrDefault();
            if (monitor == null)
            {
                message = "没有可用显示器";
                return false;
            }

            if (!Host.IsRunning)
            {
                Host.Start(Port);
            }

            Host.Name = Environment.MachineName;
            var fps = _settings.Fps >= 120 ? 144 : 60;
            var bitrate = fps >= 120 ? 35000 : 18000;
            Host.StartStream(monitor, monitor.Rect.Width, monitor.Rect.Height, fps, bitrate);

            Discovery.Stop();
            Discovery.StartHost(Environment.MachineName, Port);

            lock (_gate)
            {
                LastError = null;
                Status = $"正在监听 · {monitor.Rect.Width}×{monitor.Rect.Height}";
            }

            Changed?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            lock (_gate)
            {
                LastError = ex.ToString();
            }

            Changed?.Invoke();
            return false;
        }
    }

    public bool SelectDisplay(int index, out string message)
    {
        message = string.Empty;
        if (!Host.IsStreaming)
        {
            message = "当前没有共享画面";
            return false;
        }

        if (!Host.SwitchDisplay(index))
        {
            message = "切换显示器失败";
            return false;
        }

        Changed?.Invoke();
        return true;
    }

    public bool StartHosting(bool virtualDisplay, int fps, out string message)
    {
        message = string.Empty;
        try
        {
            MonitorInfo? monitor;
            if (virtualDisplay)
            {
                Program.Log("hosting: stop old virtual stream=" + (Host.Monitor?.IsVirtualParsec == true));
                if (_virtualDisplay != null || Host.Monitor?.IsVirtualParsec == true)
                {
                    Host.StopStream();
                }

                _virtualDisplay?.Dispose();
                _virtualDisplay = null;
                Program.Log("hosting: adding virtual display");
                _virtualDisplay = VirtualDisplaySession.TryStart(out var error);
                Program.Log("hosting: virtual display index=" + (_virtualDisplay?.Index.ToString() ?? "none") + " error=" + error);
                if (_virtualDisplay == null)
                {
                    message = error;
                    return false;
                }

                monitor = _virtualDisplay.WaitForMonitor(TimeSpan.FromSeconds(8));
                Program.Log("hosting: virtual monitor=" + (monitor?.ToString() ?? "none"));
                if (monitor == null)
                {
                    message = "虚拟显示器未出现在系统中";
                    StopHosting();
                    return false;
                }

                fps = fps >= 120 ? 144 : 60;
                var modeSet = DisplayManager.SetMode(monitor.GdiDeviceName, 2560, 1080, fps);
                Program.Log($"hosting: set mode 2560x1080@{fps} = {modeSet}");
                if (!modeSet)
                {
                    fps = 60;
                    DisplayManager.SetMode(monitor.GdiDeviceName, 2560, 1080, 60);
                }

                Thread.Sleep(900);
                monitor = DisplayManager.FindParsecMonitor() ?? monitor;
                Program.Log("hosting: stream monitor=" + monitor);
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
                Host.Start(Port);
            }

            Host.Name = Environment.MachineName;
            var bitrate = fps >= 120 ? 35000 : 18000;
            Program.Log($"hosting: start stream {monitor.GdiDeviceName} {monitor.Rect.Width}x{monitor.Rect.Height}@{fps}");
            Host.StartStream(monitor, monitor.Rect.Width, monitor.Rect.Height, fps, bitrate);
            Program.Log("hosting: stream started");

            Discovery.Stop();
            Discovery.StartHost(Environment.MachineName, Port);

            _settings.Fps = fps;
            SettingsStore.Save(_settings);

            Status = $"正在串流 {monitor.Rect.Width}×{monitor.Rect.Height}@{fps}";
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            Program.Log("hosting failed: " + ex);
            LastError = ex.ToString();
            Changed?.Invoke();
            return false;
        }
    }

    public void StopSharing()
    {
        if (_settings.AllowRemoteControl)
        {
            _settings.AllowRemoteControl = false;
            SettingsStore.Save(_settings);
        }

        StopHosting();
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
