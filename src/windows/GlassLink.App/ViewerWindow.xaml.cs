using System;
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
    private readonly string _pin;
    private readonly DispatcherQueue _dispatcher;
    private readonly VideoSurface _presenter;
    private ClientSession? _session;
    private int _videoWidth;
    private int _videoHeight;
    private DecodedFrame? _pendingFrame;
    private int _renderQueued;
    private long _frameCount;
    private DateTime _fpsWindow = DateTime.UtcNow;
    private bool _fullscreen;
    private bool _autoSized;
    private int _requestedWidth;
    private int _requestedHeight;
    private double _lastDecodeMs;
    private bool _loggedFirstFrame;

    public ViewerWindow(string host, int port, string pin)
    {
        InitializeComponent();
        Title = "GlassLink 接收端";
        _host = host;
        _port = port;
        _pin = pin;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        SystemBackdrop = new DesktopAcrylicBackdrop();
        AppWindow.Resize(new SizeInt32(1100, 640));
        HostText.Text = $"正在连接 {host}…";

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
            _session = await ClientSession.ConnectAsync(_host, _port, _pin, "Windows 客户端", CancellationToken.None);
            HostText.Text = _session.Name;
            Program.Log($"connected to {_host}:{_port}");
            _session.FrameReady += frame =>
            {
                _pendingFrame = frame;
                if (Interlocked.Exchange(ref _renderQueued, 1) == 0)
                {
                    _dispatcher.TryEnqueue(RenderPending);
                }
            };
            _session.DisplayReceived += display => _dispatcher.TryEnqueue(() =>
            {
                _videoWidth = display.Width;
                _videoHeight = display.Height;
                Program.Log("display received " + display.Width + "x" + display.Height);
                SubText.Text = $"{display.Width}×{display.Height} · {display.Fps}fps · TLS 1.3";
                FitVideo();
                AutoSizeToVideo();
            });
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
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void RenderPending()
    {
        Interlocked.Exchange(ref _renderQueued, 0);
        var frame = _pendingFrame;
        _pendingFrame = null;
        if (frame == null)
        {
            return;
        }

        try
        {
            _presenter.Present(frame.Bgra, frame.Width, frame.Height);
            if (!_loggedFirstFrame)
            {
                _loggedFirstFrame = true;
                Program.Log($"first frame {frame.Width}x{frame.Height} bytes={frame.Bgra.Length}");
            }
            _frameCount++;
            var now = DateTime.UtcNow;
            if ((now - _fpsWindow).TotalSeconds >= 1)
            {
                var fps = _frameCount / (now - _fpsWindow).TotalSeconds;
                Program.Log($"render fps={fps:F1} video={_videoWidth}x{_videoHeight}");
                StatsText.Text = $"解码 {_lastDecodeMs:F1} ms · 渲染 {fps:F0} fps · {_videoWidth}×{_videoHeight}";
                _frameCount = 0;
                _fpsWindow = now;
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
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

        _session?.SendInput(new InputMessage(Kind: "key", Vk: (int)e.Key, Button: 1));
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        _session?.SendInput(new InputMessage(Kind: "key", Vk: (int)e.Key, Button: 0));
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
        _session?.Dispose();
        _session = null;
        _presenter.Dispose();
    }
}
