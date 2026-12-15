using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GlassLink.Core.Media;
using GlassLink.Core.Net;
using GlassLink.Video;
using Microsoft.UI.Dispatching;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Microsoft.UI.Windowing;

namespace GlassLink;

public sealed partial class ViewerWindow : Window
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _name;
    private readonly DispatcherQueue _dispatcher;
    private readonly VideoSurface _presenter;
    private ClientSession? _session;
    private int _videoWidth;
    private int _videoHeight;
    private readonly object _frameGate = new();
    private DecodedFrame? _latestFrame;
    private int _framesInFlight;
    private readonly AutoResetEvent _frameSignal = new(false);
    private Thread? _renderThread;
    private volatile bool _renderRunning;
    private long _presented;
    private DateTime _fpsWindow = DateTime.UtcNow;
    private bool _fullscreen;
    private bool _autoSized;
    private int _requestedWidth;
    private int _requestedHeight;
    private double _lastDecodeMs;
    private bool _loggedFirstFrame;
    private bool _syncingDisplay;
    private int _currentDisplayIndex = -1;
    private AudioPlayer? _audio;
    private bool _audioMuted;
    private bool _loggedFirstAudio;

    public ViewerWindow(string host, int port, string name)
    {
        InitializeComponent();
        Title = "GlassLink 接收端";
        _host = host;
        _port = port;
        _name = name;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        Root.RequestedTheme = string.Equals(
            Services.SettingsStore.Load().Theme, "light", StringComparison.OrdinalIgnoreCase)
            ? ElementTheme.Light
            : ElementTheme.Dark;
        SystemBackdrop = new DesktopAcrylicBackdrop();
        AppWindow.Resize(new SizeInt32(1100, 640));
        HostText.Text = string.IsNullOrWhiteSpace(name) || name == host ? $"正在连接 {host}…" : $"正在连接 {name} ({host})…";

        _presenter = new VideoSurface(VideoPanel);

        Root.Loaded += OnLoaded;
        Root.SizeChanged += (_, _) => FitVideo();
        Root.PointerMoved += OnPointerMoved;
        Root.PointerPressed += OnPointerPressed;
        Root.PointerReleased += OnPointerReleased;
        Root.PointerWheelChanged += OnPointerWheel;
        Root.KeyDown += OnKeyDown;
        Root.KeyUp += OnKeyUp;
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        try
        {
            _session = await ClientSession.ConnectAsync(_host, _port, "Windows 客户端", CancellationToken.None);
            var deviceId = string.IsNullOrEmpty(_session.DeviceId) ? "无设备 ID" : _session.DeviceId;
            HostText.Text = $"{_session.Name} · {deviceId}";
            Program.Log($"connected to {_host}:{_port} name={_session.Name} deviceId={deviceId} deviceType={_session.DeviceType}");
            _session.FrameReady += frame =>
            {
                lock (_frameGate)
                {
                    _latestFrame = frame;
                }

                _frameSignal.Set();
            };
            _renderRunning = true;
            _renderThread = new Thread(RenderLoop)
            {
                IsBackground = true,
                Name = "GlassLink.Render",
                Priority = ThreadPriority.AboveNormal
            };
            _renderThread.Start();
            _session.DisplayReceived += display => _dispatcher.TryEnqueue(() =>
            {
                var changed = _videoWidth != display.Width || _videoHeight != display.Height;
                _videoWidth = display.Width;
                _videoHeight = display.Height;
                if (changed)
                {
                    _autoSized = false;
                }

                Program.Log("display received " + display.Width + "x" + display.Height +
                    " index=" + display.DisplayIndex + " name=" + display.DisplayName);
                SubText.Text = string.IsNullOrEmpty(display.DisplayName)
                    ? $"{display.Width}×{display.Height} · {display.Fps}fps · TLS 1.3"
                    : $"{display.Width}×{display.Height} · {display.Fps}fps · {display.DisplayName}";
                FitVideo();
                AutoSizeToVideo();
            });
            _session.DisplaysReceived += displays => _dispatcher.TryEnqueue(() => ApplyDisplays(displays));
            _session.AudioReceived += OnAudioPacket;
            _session.LocalStats += stats => _dispatcher.TryEnqueue(() =>
            {
                _lastDecodeMs = stats.DecodeMs;
                StatsText.Text = $"解码 {stats.DecodeMs:F1} ms · 接收 {stats.Fps:F0} fps · {_videoWidth}×{_videoHeight}";
            });
            _session.Closed += reason => _dispatcher.TryEnqueue(() => ShowError(reason));
            _session.RequestKeyFrame();
            FitVideo();

            if (Environment.GetEnvironmentVariable("GLASSLINK_TEST_INPUT") == "1")
            {
                _session.SendInput(new InputMessage(Kind: "move", X: 0.5, Y: 0.5));
                Program.Log("test input sent");
            }

            if (int.TryParse(Environment.GetEnvironmentVariable("GLASSLINK_TEST_SELECT_DISPLAY"), out var testDisplay))
            {
                await Task.Delay(1500);
                Program.Log("test select display " + testDisplay);
                _session.SelectDisplay(testDisplay);
                await Task.Delay(2500);
                if (Environment.GetEnvironmentVariable("GLASSLINK_TEST_INPUT") == "1")
                {
                    _session.SendInput(new InputMessage(Kind: "move", X: 0.5, Y: 0.5));
                    Program.Log("test input sent after display switch");
                }
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ApplyDisplays(DisplaysMessage message)
    {
        var items = message.Displays ?? Array.Empty<DisplayEntryDto>();
        Program.Log("displays received count=" + items.Length + " " + string.Join(" | ", items.Select(d =>
            $"#{d.Index} {d.Name} {d.Width}x{d.Height} primary={d.Primary} virtual={d.Virtual} active={d.Active}")));

        _syncingDisplay = true;
        try
        {
            DisplayCombo.Items.Clear();
            foreach (var display in items)
            {
                var tags = new List<string>();
                if (display.Primary)
                {
                    tags.Add("主屏");
                }

                if (display.Virtual)
                {
                    tags.Add("虚拟屏");
                }

                var suffix = tags.Count > 0 ? " · " + string.Join(" / ", tags) : string.Empty;
                DisplayCombo.Items.Add(new ComboBoxItem
                {
                    Content = $"#{display.Index} · {display.Name} · {display.Width}×{display.Height}{suffix}",
                    Tag = display.Index
                });
            }

            var active = items.FirstOrDefault(d => d.Active);
            if (active != null)
            {
                _currentDisplayIndex = active.Index;
                DisplayCombo.SelectedIndex = Array.FindIndex(items, d => d.Index == active.Index);
            }

            DisplayCombo.Visibility = items.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _syncingDisplay = false;
        }
    }

    private void DisplayCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingDisplay || _session == null)
        {
            return;
        }

        if (DisplayCombo.SelectedItem is not ComboBoxItem item || item.Tag is not int index || index == _currentDisplayIndex)
        {
            return;
        }

        _currentDisplayIndex = index;
        Program.Log("selecting display #" + index);
        _session.SelectDisplay(index);
    }

    private void RenderLoop()
    {
        while (_renderRunning && _session != null)
        {
            _frameSignal.WaitOne(50);
            if (!_renderRunning)
            {
                return;
            }

            DecodedFrame? frame;
            lock (_frameGate)
            {
                frame = _latestFrame;
                _latestFrame = null;
            }

            if (frame == null)
            {
                continue;
            }

            try
            {
                _presenter.Present(frame.Bgra, frame.Width, frame.Height);
                if (!_loggedFirstFrame)
                {
                    _loggedFirstFrame = true;
                    Program.Log($"first frame {frame.Width}x{frame.Height} bytes={frame.Bgra.Length}");
                }

                _presented++;
                var now = DateTime.UtcNow;
                if ((now - _fpsWindow).TotalSeconds >= 1)
                {
                    var fps = _presented / (now - _fpsWindow).TotalSeconds;
                    Program.Log($"render fps={fps:F1} video={_videoWidth}x{_videoHeight}");
                    _presented = 0;
                    _fpsWindow = now;
                    var text = $"解码 {_lastDecodeMs:F1} ms · 渲染 {fps:F0} fps · {_videoWidth}×{_videoHeight}";
                    _dispatcher.TryEnqueue(() => StatsText.Text = text);
                }
            }
            catch (Exception ex)
            {
                Program.Log("render failed: " + ex.Message);
            }
        }
    }

    private void AutoSizeToVideo()
    {
        if (_autoSized || _videoWidth <= 0 || _videoHeight <= 0)
        {
            return;
        }

        _autoSized = true;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var maxWidth = Math.Max(420, (int)(area.Width * 0.9));
        var maxHeight = Math.Max(320, (int)(area.Height * 0.85));
        var ratio = _videoWidth / (double)_videoHeight;
        var height = maxHeight;
        var width = (int)(height * ratio);
        if (width > maxWidth)
        {
            width = maxWidth;
            height = (int)(width / ratio);
        }

        width = Math.Max(320, width);
        height = Math.Max(280, height);
        AppWindow.ResizeClient(new SizeInt32(width, height));
        AppWindow.Move(new PointInt32(
            area.X + Math.Max(0, (area.Width - width) / 2),
            area.Y + Math.Max(0, (area.Height - height) / 2)));
    }

    private void FitVideo()
    {
        if (_videoWidth <= 0 || _videoHeight <= 0)
        {
            return;
        }

        var availableWidth = VideoHost.ActualWidth;
        var availableHeight = VideoHost.ActualHeight;
        if (availableWidth <= 0 || availableHeight <= 0)
        {
            return;
        }

        var scale = Math.Min(availableWidth / _videoWidth, availableHeight / _videoHeight);
        var dipWidth = _videoWidth * scale;
        var dipHeight = _videoHeight * scale;
        VideoPanel.Width = dipWidth;
        VideoPanel.Height = dipHeight;

        var rasterization = Root.XamlRoot?.RasterizationScale ?? 1.0;
        var pixelWidth = (int)Math.Round(dipWidth * rasterization / 2) * 2;
        var pixelHeight = (int)Math.Round(dipHeight * rasterization / 2) * 2;
        if (pixelWidth > 0 && pixelHeight > 0 &&
            (Math.Abs(pixelWidth - _requestedWidth) > 2 || Math.Abs(pixelHeight - _requestedHeight) > 2))
        {
            _requestedWidth = pixelWidth;
            _requestedHeight = pixelHeight;
            _session?.SetOutputSize(pixelWidth, pixelHeight);
            Program.Log($"fit panel={dipWidth:F0}x{dipHeight:F0} pixels={pixelWidth}x{pixelHeight} video={_videoWidth}x{_videoHeight}");
        }
    }

    private bool TryMap(Windows.Foundation.Point point, out double x, out double y)
    {
        x = 0;
        y = 0;
        if (VideoPanel.ActualWidth <= 0 || VideoPanel.ActualHeight <= 0)
        {
            return false;
        }

        var nx = point.X / VideoPanel.ActualWidth;
        var ny = point.Y / VideoPanel.ActualHeight;
        if (nx < 0 || nx > 1 || ny < 0 || ny > 1)
        {
            return false;
        }

        x = nx;
        y = ny;
        return true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_session == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(VideoPanel);
        if (TryMap(point.Position, out var x, out var y))
        {
            _session.SendInput(new InputMessage(Kind: "move", X: x, Y: y));
        }
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        if (_session == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(VideoPanel);
        if (TryMap(point.Position, out var x, out var y))
        {
            Root.CapturePointer(e.Pointer);
            var button = point.Properties.IsRightButtonPressed ? 1 : 0;
            _session.SendInput(new InputMessage(Kind: "down", X: x, Y: y, Button: button));
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_session == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(VideoPanel);
        if (TryMap(point.Position, out var x, out var y))
        {
            _session.SendInput(new InputMessage(Kind: "up", X: x, Y: y));
        }

        Root.ReleasePointerCapture(e.Pointer);
    }

    private void OnPointerWheel(object sender, PointerRoutedEventArgs e)
    {
        if (_session == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(VideoPanel);
        if (TryMap(point.Position, out var x, out var y))
        {
            _session.SendInput(new InputMessage(Kind: "wheel", X: x, Y: y, Delta: point.Properties.MouseWheelDelta));
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && !_fullscreen)
        {
            Close();
            return;
        }

        if (IsFromDisplayCombo(e.OriginalSource))
        {
            return;
        }

        _session?.SendInput(new InputMessage(Kind: "key", Vk: (int)e.Key, Button: 1));
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (IsFromDisplayCombo(e.OriginalSource))
        {
            return;
        }

        _session?.SendInput(new InputMessage(Kind: "key", Vk: (int)e.Key, Button: 0));
    }

    private bool IsFromDisplayCombo(object? source)
    {
        var node = source as DependencyObject;
        while (node != null)
        {
            if (ReferenceEquals(node, DisplayCombo))
            {
                return true;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    private void OnAudioPacket(byte[] data, long ptsUs)
    {
        try
        {
            var player = _audio;
            if (player == null)
            {
                player = new AudioPlayer();
                player.IsMuted = _audioMuted;
                player.Stats += OnAudioStats;
                _audio = player;
                Program.Log($"audio out opened device=\"{player.OutputDevice}\" latency={player.LatencyMs}ms");
            }

            player.Push(data, ptsUs);
            if (!_loggedFirstAudio)
            {
                _loggedFirstAudio = true;
                Program.Log($"audio rx first packet bytes={data.Length} ptsUs={ptsUs}");
            }
        }
        catch (Exception ex)
        {
            Program.Log("audio out failed: " + ex.Message);
            _audio?.Dispose();
            _audio = null;
        }
    }

    private void OnAudioStats(AudioPlayerStats stats)
    {
        Program.Log($"audio rx packets={stats.Received} dropped={stats.Dropped} underrun={stats.Underruns} played={stats.PlayedFrames} buffered={stats.BufferedMs}ms rms={stats.RmsDb:F1}dB");
        _dispatcher.TryEnqueue(() =>
        {
            AudioText.Text = _audioMuted
                ? $"声音已静音 · 收 {stats.Received}"
                : $"声音 48kHz · 收 {stats.Received} · 欠载 {stats.Underruns} · {stats.RmsDb:F0} dB";
        });
    }

    private void Audio_Click(object sender, RoutedEventArgs e)
    {
        _audioMuted = !_audioMuted;
        if (_audio != null)
        {
            _audio.IsMuted = _audioMuted;
        }

        AudioButton.Content = _audioMuted ? "已静音" : "声音";
        AudioText.Text = _audioMuted ? "声音已静音" : string.Empty;
        Program.Log("audio mute " + _audioMuted);
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        if (_fullscreen)
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Default);
            FullscreenButton.Content = "全屏";
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            FullscreenButton.Content = "窗口";
        }

        _fullscreen = !_fullscreen;
        DispatcherQueue.TryEnqueue(FitVideo);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ShowError(string message)
    {
        ErrorText.Text = string.IsNullOrWhiteSpace(message) ? "连接已断开" : message;
        ErrorOverlay.Visibility = Visibility.Visible;
        StatsText.Text = "连接已断开";
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _renderRunning = false;
        _frameSignal.Set();
        _renderThread?.Join(500);
        _session?.Dispose();
        _session = null;
        if (_audio != null)
        {
            _audio.Dispose();
            _audio = null;
            Program.Log("audio out closed");
        }

        _presenter.Dispose();
    }
}
