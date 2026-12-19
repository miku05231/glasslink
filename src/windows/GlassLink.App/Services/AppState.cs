using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GlassLink.Core.Display;
using GlassLink.Core.Net;
using GlassLink.Core.Vdd;

namespace GlassLink.Services;

public sealed class AppState : IDisposable
{
    private enum HostMode
    {
        None,
        Mirror,
        Virtual
    }

    private readonly object _gate = new();
    private readonly object _lifecycle = new();
    private readonly AppSettings _settings;
    private VirtualDisplaySession? _virtualDisplay;
    private HostMode _mode = HostMode.None;
    private bool _disposed;
    private int _clientGeneration;

    public AppState()
    {
        _settings = SettingsStore.Load();
        Host.Trace += message => Program.Log("host: " + message);
        Host.ClientConnected += message => Program.Log("host client connected: " + message);
        Host.ClientConnecting = () => Task.Run(PrepareClientStream);
        Host.ClientsDrained += OnClientsDrained;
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
            if (string.Equals(host.DeviceId, Host.DeviceId, StringComparison.OrdinalIgnoreCase))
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

    /// <summary>True only while frames are actually being captured/encoded for a connected client.</summary>
    public bool IsHosting => Host.IsStreaming;

    /// <summary>True while the TCP listener is armed and accepting clients.</summary>
    public bool IsListening => Host.IsRunning;

    /// <summary>Listener is up but no client has connected yet (no virtual display or encoder exists).</summary>
    public bool IsWaitingForClient => Host.IsRunning && !Host.IsStreaming;

    public int Fps => Host.IsStreaming ? Host.Fps : NormalizeFps(_settings.Fps);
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
    public string DeviceId => Host.DeviceId;
    public string DeviceType => Host.DeviceType;
    public string DeviceName
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("GLASSLINK_DEVICE_NAME");
            return string.IsNullOrWhiteSpace(custom) ? Environment.MachineName : custom.Trim();
        }
    }
    public int Clients => Host.ClientCount;
    public int Port { get; } = ResolvePort();

    private static int ResolvePort()
    {
        var raw = Environment.GetEnvironmentVariable("GLASSLINK_PORT");
        return int.TryParse(raw, out var port) && port > 1024 && port < 65536 ? port : 45833;
    }

    public event Action? Changed;

    public void Initialize()
    {
        Discovery.StartClient();
        if (!_settings.AllowRemoteControl)
        {
            return;
        }

        var ok = ArmHosting(false, NormalizeFps(_settings.Fps), out var message);
        Program.Log(ok
            ? $"auto listen started deviceId={Host.DeviceId} deviceType={Host.DeviceType}"
            : "auto listen failed: " + message);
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
            if (!Host.IsRunning && !ArmHosting(false, NormalizeFps(_settings.Fps), out message))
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

    public static int NormalizeFps(int fps) => fps switch
    {
        >= 200 => 240,
        >= 130 => 144,
        >= 100 => 120,
        _ => 60
    };

    public static int BitrateFor(int fps) => fps switch
    {
        >= 200 => 60000,
        >= 130 => 42000,
        >= 100 => 35000,
        _ => 18000
    };

    private static bool ApplyVirtualMode(string device, int fps)
    {
        // Parsec VDD exposes 2560x1080; Virtual Display Driver defaults to 16:9 modes.
        foreach (var (width, height) in new[] { (2560, 1080), (2560, 1440), (1920, 1080) })
        {
            if (DisplayManager.SetMode(device, width, height, fps))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Arms the listener. Like Sunshine, no virtual display is created and no frames are captured
    /// until a client actually connects; the virtual display is released when the last client leaves.
    /// </summary>
    public bool StartHosting(bool virtualDisplay, int fps, out string message)
        => ArmHosting(virtualDisplay, fps, out message);

    private bool ArmHosting(bool virtualDisplay, int fps, out string message)
    {
        message = string.Empty;
        lock (_lifecycle)
        {
            try
            {
                fps = NormalizeFps(fps);
                _mode = virtualDisplay ? HostMode.Virtual : HostMode.Mirror;
                _settings.Fps = fps;
                _settings.CaptureFps = fps;
                SettingsStore.Save(_settings);
                Host.Name = DeviceName;

                if (!Host.IsRunning)
                {
                    Host.Start(Port);
                }

                if (Host.IsStreaming)
                {
                    // Mode changed while a client is already connected: apply immediately.
                    RestartActiveStreamLocked(fps);
                    lock (_gate)
                    {
                        Status = $"正在串流 {Host.Width}×{Host.Height}@{fps}";
                    }
                }
                else
                {
                    lock (_gate)
                    {
                        Status = virtualDisplay ? "等待连接 · 虚拟显示器模式" : "等待连接 · 镜像本机屏幕";
                    }
                }

                Discovery.Stop();
                Discovery.StartHost(DeviceName, Port, Host.DeviceId, Host.DeviceType);

                lock (_gate)
                {
                    LastError = null;
                }

                Program.Log($"hosting: armed mode={_mode} fps={fps} virtual={virtualDisplay} streaming={Host.IsStreaming}");
                Changed?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                Program.Log("hosting failed: " + ex);
                StopStreamAndDisplayLocked();
                lock (_gate)
                {
                    LastError = ex.ToString();
                }

                Changed?.Invoke();
                return false;
            }
        }
    }

    /// <summary>Called on a connection task after the client's hello, before the welcome is sent.</summary>
    private void PrepareClientStream()
    {
        lock (_lifecycle)
        {
            if (_disposed || _mode == HostMode.None)
            {
                throw new InvalidOperationException("主机当前未开启共享，请先在电脑端点「镜像本机屏幕」或「添加虚拟显示器」");
            }

            if (Host.IsStreaming)
            {
                return;
            }

            var fps = NormalizeFps(_settings.Fps);
            Program.Log($"hosting: client connected, preparing mode={_mode} fps={fps}");
            try
            {
                StartStreamForModeLocked(fps);
            }
            catch (Exception ex)
            {
                StopStreamAndDisplayLocked();
                Program.Log("hosting: prepare failed: " + ex.Message);
                lock (_gate)
                {
                    Status = "共享准备失败";
                    LastError = ex.Message;
                }

                Changed?.Invoke();
                throw new InvalidOperationException(ex.Message);
            }

            lock (_gate)
            {
                LastError = null;
                Status = $"正在串流 {Host.Width}×{Host.Height}@{Host.Fps}";
            }

            Program.Log($"hosting: stream started on client connect {Host.Width}×{Host.Height}@{Host.Fps}");
            Changed?.Invoke();
        }
    }

    private void StartStreamForModeLocked(int fps)
    {
        Host.Name = DeviceName;
        var bitrate = BitrateFor(fps);
        MonitorInfo monitor;

        if (_mode == HostMode.Virtual)
        {
            DisposeVirtualDisplayLocked();
            Program.Log("hosting: adding virtual display");
            var session = VirtualDisplaySession.TryStart(out var error);
            Program.Log("hosting: virtual display index=" + (session?.Index.ToString() ?? "none") + " error=" + error);
            if (session == null)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "虚拟显示器创建失败，请检查虚拟显示驱动" : error);
            }

            _virtualDisplay = session;
            var created = session.WaitForMonitor(TimeSpan.FromSeconds(8));
            Program.Log("hosting: virtual monitor=" + (created?.ToString() ?? "none"));
            if (created == null)
            {
                throw new InvalidOperationException("虚拟显示器未出现在系统中");
            }

            var virtualDevice = created.GdiDeviceName;
            var modeSet = ApplyVirtualMode(virtualDevice, fps);
            Program.Log($"hosting: set mode @{fps} = {modeSet}");
            if (!modeSet)
            {
                fps = 60;
                modeSet = ApplyVirtualMode(virtualDevice, fps);
                Program.Log($"hosting: fallback mode @60 = {modeSet}");
            }

            Thread.Sleep(900);
            monitor = DisplayManager.GetMonitors().FirstOrDefault(m =>
                string.Equals(m.GdiDeviceName, virtualDevice, StringComparison.OrdinalIgnoreCase)) ?? created;
            Program.Log("hosting: stream monitor=" + monitor);
        }
        else
        {
            var monitors = DisplayManager.GetMonitors();
            var found = monitors.FirstOrDefault(m => m.IsPrimary && !m.IsVirtual)
                ?? monitors.FirstOrDefault(m => !m.IsVirtual);
            if (found == null)
            {
                throw new InvalidOperationException("没有可用显示器");
            }

            monitor = found;
        }

        Program.Log($"hosting: start stream {monitor.GdiDeviceName} {monitor.Rect.Width}x{monitor.Rect.Height}@{fps}");
        try
        {
            Host.StartStream(monitor, monitor.Rect.Width, monitor.Rect.Height, fps, bitrate);
        }
        catch
        {
            DisposeVirtualDisplayLocked();
            throw;
        }
    }

    private void RestartActiveStreamLocked(int fps)
    {
        if (!Host.IsStreaming)
        {
            return;
        }

        var monitor = Host.Monitor;
        var modeMatches = monitor != null &&
            (_mode == HostMode.Virtual ? monitor.IsVirtual : !monitor.IsVirtual);
        if (modeMatches && monitor != null)
        {
            if (_mode == HostMode.Virtual)
            {
                ApplyVirtualMode(monitor.GdiDeviceName, fps);
            }

            Host.StartStream(monitor, monitor.Rect.Width, monitor.Rect.Height, fps, BitrateFor(fps));
            Program.Log($"hosting: restarted stream {monitor.GdiDeviceName} @{fps}");
            return;
        }

        Host.StopStream();
        DisposeVirtualDisplayLocked();
        StartStreamForModeLocked(fps);
    }

    /// <summary>Runs on a connection task after the last client is gone; releases display only if still idle.</summary>
    private void OnClientsDrained()
    {
        var generation = Interlocked.Increment(ref _clientGeneration);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(200);
            }
            catch
            {
            }

            lock (_lifecycle)
            {
                if (_disposed || _mode == HostMode.None || generation != Volatile.Read(ref _clientGeneration))
                {
                    return;
                }

                if (Host.HasActiveConnections)
                {
                    return;
                }

                if (!Host.IsStreaming && _virtualDisplay == null)
                {
                    return;
                }

                Program.Log("hosting: last client disconnected, releasing stream and virtual display");
                StopStreamAndDisplayLocked();
                lock (_gate)
                {
                    Status = _mode == HostMode.Virtual
                        ? "等待连接 · 虚拟显示器模式"
                        : "等待连接 · 镜像本机屏幕";
                }

                Changed?.Invoke();
            }
        });
    }

    private void DisposeVirtualDisplayLocked()
    {
        var display = _virtualDisplay;
        _virtualDisplay = null;
        if (display == null)
        {
            return;
        }

        try
        {
            display.Dispose();
        }
        catch (Exception ex)
        {
            Program.Log("hosting: virtual display dispose failed: " + ex.Message);
        }
    }

    private void StopStreamAndDisplayLocked()
    {
        try
        {
            Host.StopStream();
        }
        catch (Exception ex)
        {
            Program.Log("hosting: stop stream failed: " + ex.Message);
        }

        DisposeVirtualDisplayLocked();
    }

    /// <summary>Re-encodes the current monitor at a new frame rate without dropping listeners.</summary>
    public bool RestartWithFps(int fps, out string message)
    {
        message = string.Empty;
        try
        {
            fps = NormalizeFps(fps);
            lock (_lifecycle)
            {
                _settings.Fps = fps;
                _settings.CaptureFps = fps;
                SettingsStore.Save(_settings);

                if (Host.IsStreaming)
                {
                    RestartActiveStreamLocked(fps);
                    lock (_gate)
                    {
                        Status = $"正在串流 {Host.Width}×{Host.Height}@{fps}";
                    }

                    Program.Log($"fps changed to {fps} bitrate={BitrateFor(fps)}");
                }
                else if (Host.IsRunning)
                {
                    lock (_gate)
                    {
                        Status = _mode == HostMode.Virtual
                            ? "等待连接 · 虚拟显示器模式"
                            : "等待连接 · 镜像本机屏幕";
                    }
                }

                Changed?.Invoke();
                return true;
            }
        }
        catch (Exception ex)
        {
            message = ex.Message;
            Program.Log("RestartWithFps failed: " + ex);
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
        lock (_lifecycle)
        {
            Interlocked.Increment(ref _clientGeneration);
            _mode = HostMode.None;
            try
            {
                Host.StopStream();
            }
            catch
            {
            }

            DisposeVirtualDisplayLocked();

            try
            {
                Host.Stop();
            }
            catch
            {
            }

            try
            {
                Discovery.Stop();
                Discovery.StartClient();
            }
            catch
            {
            }

            lock (_gate)
            {
                Status = "已停止共享";
            }
        }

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
        if (VirtualDisplayDriver.IsInstalled())
        {
            return "Virtual Display Driver 就绪";
        }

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

        return "未检测到虚拟显示驱动";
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
