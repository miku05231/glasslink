using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GlassLink.Core.Display;
using GlassLink.Core.Net;
using GlassLink.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace GlassLink;

public sealed partial class MainWindow : Window
{
    private readonly AppState _state = new();
    private readonly DispatcherQueue _dispatcher;
    private readonly List<Window> _viewers = new();
    private Brush _textMain = null!;
    private Brush _textDim = null!;
    private Brush _accent = null!;
    private Brush _subtleFill = null!;
    private Brush _subtleBorder = null!;
    private Brush _navActive = null!;
    private Brush _accentGradient = null!;
    private Brush _primaryText = null!;
    private Brush _mint = null!;
    private const string PcGlyph = "";
    private const string PhoneGlyph = "";
    private bool _light;
    internal Action<string>? SetTrayTip { get; set; }
    internal bool AllowClose { get; set; }
    internal Action? HintToTray { get; set; }

    private bool _syncingUi;
    private string _displaySignature = string.Empty;
    private bool _syncingAudio;

    public MainWindow()
    {
        InitializeComponent();
        Title = "GlassLink";
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new SizeInt32(1220, 800));

        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _state.Changed += () => _dispatcher.TryEnqueue(UpdateUi);
        _state.Initialize();
        AppWindow.Closing += (_, args) =>
        {
            if (!AllowClose)
            {
                args.Cancel = true;
                AppWindow.Hide();
                Program.Log("main window hidden to tray");
                HintToTray?.Invoke();
            }
        };
        Closed += (_, _) =>
        {
            _state.Dispose();
            foreach (var viewer in _viewers.ToArray())
            {
                viewer.Close();
            }
        };

        ApplyTheme(_state.Theme);
        ShowPanel("home");
        UpdateUi();

        _ = EnsureVisibleAsync();
    }

    private async Task EnsureVisibleAsync()
    {
        try
        {
            foreach (var delay in new[] { 400, 1500 })
            {
                await Task.Delay(delay);
                if (AppWindow.Presenter is OverlappedPresenter presenter &&
                    presenter.State == OverlappedPresenterState.Minimized)
                {
                    presenter.Restore();
                    Program.Log("startup restore");
                }
            }
        }
        catch (Exception ex)
        {
            Program.Log("startup restore failed: " + ex.Message);
        }
    }

    private void ApplyTheme(string theme)
    {
        _light = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        Root.RequestedTheme = _light ? ElementTheme.Light : ElementTheme.Dark;

        // Explicit palette: Application.Current.Resources resolves theme dictionaries
        // against the system theme, not the element theme, so code-side brushes cannot
        // come from there.
        _textMain = new SolidColorBrush(_light ? Color.FromArgb(255, 0x1A, 0x1A, 0x1A) : Color.FromArgb(255, 0xFF, 0xFF, 0xFF));
        _textDim = new SolidColorBrush(_light ? Color.FromArgb(255, 0x61, 0x61, 0x61) : Color.FromArgb(255, 0xC5, 0xC5, 0xC5));
        _accent = new SolidColorBrush(_light ? Color.FromArgb(255, 0x00, 0x5F, 0xB8) : Color.FromArgb(255, 0x60, 0xCD, 0xFF));
        _subtleFill = new SolidColorBrush(_light ? Color.FromArgb(255, 0xFA, 0xFA, 0xFA) : Color.FromArgb(20, 0xFF, 0xFF, 0xFF));
        _subtleBorder = new SolidColorBrush(_light ? Color.FromArgb(255, 0xE5, 0xE5, 0xE5) : Color.FromArgb(26, 0xFF, 0xFF, 0xFF));
        _navActive = new SolidColorBrush(_light ? Color.FromArgb(255, 0xED, 0xED, 0xED) : Color.FromArgb(30, 0xFF, 0xFF, 0xFF));
        _primaryText = new SolidColorBrush(_light ? Color.FromArgb(255, 0xFF, 0xFF, 0xFF) : Color.FromArgb(255, 0x00, 0x00, 0x00));
        _mint = new SolidColorBrush(_light ? Color.FromArgb(255, 0x0F, 0x7B, 0x5A) : Color.FromArgb(255, 0x6B, 0xE3, 0xB8));
        _accentGradient = _accent;

        ThemeLightButton.Background = _light ? _accent : _subtleFill;
        ThemeDarkButton.Background = _light ? _subtleFill : _accent;
        ThemeLightButton.Foreground = _light ? _primaryText : _textMain;
        ThemeDarkButton.Foreground = _light ? _textMain : _primaryText;

        var bar = AppWindow.TitleBar;
        var fg = _light ? Color.FromArgb(255, 0x1A, 0x1A, 0x1A) : Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
        var dim = _light ? Color.FromArgb(255, 0x8A, 0x8A, 0x8A) : Color.FromArgb(255, 0x8A, 0x8A, 0x8A);
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = fg;
        bar.ButtonInactiveForegroundColor = dim;
        bar.ButtonHoverForegroundColor = fg;
        bar.ButtonPressedForegroundColor = fg;
        bar.ButtonHoverBackgroundColor = _light ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(24, 0xFF, 0xFF, 0xFF);
        bar.ButtonPressedBackgroundColor = _light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(36, 0xFF, 0xFF, 0xFF);

        UpdateUi();
    }

    private void ThemeLight_Click(object sender, RoutedEventArgs e) => SwitchTheme("light");

    private void ThemeDark_Click(object sender, RoutedEventArgs e) => SwitchTheme("dark");

    private void SwitchTheme(string theme)
    {
        _state.SetTheme(theme);
        ApplyTheme(theme);
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string tag)
        {
            ShowPanel(tag);
        }
    }

    private void ShowPanel(string tag)
    {
        HomePanel.Visibility = tag == "home" ? Visibility.Visible : Visibility.Collapsed;
        HostPanel.Visibility = tag == "host" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;

        foreach (var button in new[] { NavHome, NavHost, NavSettings })
        {
            var active = string.Equals(button.Tag as string, tag, StringComparison.Ordinal);
            button.Background = active
                ? _navActive
                : new SolidColorBrush(Colors.Transparent);
        }
    }

    private void UpdateUi()
    {
        TitleStatus.Text = _state.Status;
        var live = _state.IsHosting || _state.IsListening;
        StatusBarState.Text = _state.Status;
        StatusBarDriver.Text = _state.DriverStatus();
        StatusBarDevice.Text = $"设备 {_state.DeviceId}";
        StatusBarClients.Text = $"{_state.Clients} 个连接";
        var tip = _state.IsHosting || _state.IsListening
            ? $"GlassLink · {_state.Status} · {_state.Clients} 个连接"
            : $"GlassLink · {_state.Status}";
        SetTrayTip?.Invoke(tip);
        StatusBarDot.Foreground = live
            ? new SolidColorBrush(_light ? Color.FromArgb(255, 0x0F, 0x7B, 0x5A) : Color.FromArgb(255, 0x6B, 0xE3, 0xB8))
            : new SolidColorBrush(_light ? Color.FromArgb(255, 0x8A, 0x8A, 0x8A) : Color.FromArgb(135, 0xFF, 0xFF, 0xFF));
        SidebarDeviceName.Text = _state.DeviceName;
        SidebarDeviceId.Text = _state.DeviceId;
        DeviceNameText.Text = _state.DeviceName;
        DeviceIdText.Text = _state.DeviceId;
        LocalDeviceIcon.Glyph = _state.DeviceType == DeviceTypes.Phone ? PhoneGlyph : PcGlyph;
        var driver = _state.DriverStatus();
        DriverText.Text = driver;
        HostDriverText.Text = driver;

        var hosting = _state.IsHosting;
        HostDeviceIdText.Text = _state.DeviceId;
        HostingStateText.Text = hosting ? "正在共享" : "未共享";
        StreamInfoText.Text = hosting
            ? $"{_state.Host.Width}×{_state.Host.Height}@{_state.Host.Fps}"
            : "—";
        ClientCountText.Text = $"{_state.Clients} 个连接";
        HostClientsText.Text = _state.Clients.ToString();
        HostResText.Text = hosting ? $"{_state.Host.Width}×{_state.Host.Height}" : "—";
        HostStatusText.Text = _state.Status;
        HostErrorText.Text = _state.LastError ?? string.Empty;
        StartVirtualButton.IsEnabled = _state.Host.Monitor?.IsVirtual != true;

        _syncingUi = true;
        try
        {
            RemoteControlSwitch.IsOn = _state.AllowRemoteControl;
            RemoteControlHint.Text = _state.AllowRemoteControl
                ? (_state.IsListening ? $"正在监听 · 设备 ID {_state.DeviceId}" : "已开启，尚未开始监听")
                : "当前：未监听";
            HostDisplayCombo.IsEnabled = hosting;
            SyncHostDisplayCombo();

            var fpsIndex = _state.Fps >= 200 ? 3 : _state.Fps >= 130 ? 2 : _state.Fps >= 100 ? 1 : 0;
            if (FpsCombo.SelectedIndex != fpsIndex)
            {
                FpsCombo.SelectedIndex = fpsIndex;
            }

            _syncingAudio = true;
            AudioToggle.IsOn = _state.AudioEnabled;
            AudioToggle.IsEnabled = hosting;
            _syncingAudio = false;
        }
        finally
        {
            _syncingUi = false;
        }

        RebuildDeviceList();
    }

    private void SyncHostDisplayCombo()
    {
        var displays = _state.Displays;
        var signature = string.Join('|', displays.Select(d =>
            $"{d.GdiDeviceName}:{d.Rect.Width}x{d.Rect.Height}:{d.IsPrimary}:{d.IsVirtual}"));
        if (!string.Equals(signature, _displaySignature, StringComparison.Ordinal))
        {
            _displaySignature = signature;
            HostDisplayCombo.Items.Clear();
            for (var i = 0; i < displays.Count; i++)
            {
                var monitor = displays[i];
                var tags = new List<string>();
                if (monitor.IsPrimary)
                {
                    tags.Add("主屏");
                }

                if (monitor.IsVirtual)
                {
                    tags.Add("虚拟屏");
                }

                var name = string.IsNullOrWhiteSpace(monitor.Description) ? monitor.GdiDeviceName : monitor.Description;
                var suffix = tags.Count > 0 ? " · " + string.Join(" / ", tags) : string.Empty;
                HostDisplayCombo.Items.Add(new ComboBoxItem
                {
                    Content = $"#{i} · {name} · {monitor.Rect.Width}×{monitor.Rect.Height}{suffix}",
                    Tag = i
                });
            }
        }

        var active = _state.SelectedDisplayIndex;
        HostDisplayCombo.SelectedIndex = active >= 0 && active < HostDisplayCombo.Items.Count ? active : -1;
    }

    private async void RemoteControl_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingUi)
        {
            return;
        }

        var enabled = RemoteControlSwitch.IsOn;
        var result = await Task.Run(() =>
        {
            var ok = _state.SetAllowRemoteControl(enabled, out var message);
            return (ok, message);
        });

        UpdateUi();
        if (!result.ok)
        {
            await ShowErrorAsync("无法开启远程控制", result.message);
        }
    }

    private async void HostDisplay_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUi || HostDisplayCombo.SelectedItem is not ComboBoxItem item || item.Tag is not int index)
        {
            return;
        }

        var result = await Task.Run(() =>
        {
            var ok = _state.SelectDisplay(index, out var message);
            return (ok, message);
        });

        if (!result.ok)
        {
            await ShowErrorAsync("切换显示器失败", result.message);
        }

        UpdateUi();
    }

    private void RebuildDeviceList()
    {
        DeviceList.Children.Clear();
        var hosts = _state.DiscoveredHosts.ToArray();
        DiscoveryHint.Text = hosts.Length == 0 ? "搜索中…" : $"{hosts.Length} 台";

        if (hosts.Length == 0)
        {
            DeviceList.Children.Add(new TextBlock
            {
                Text = "未发现设备",
                FontSize = 11,
                Margin = new Thickness(10, 2, 0, 0),
                Foreground = _textDim
            });
            return;
        }

        foreach (var host in hosts)
        {
            var content = new Grid { ColumnSpacing = 10 };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var isPhone = string.Equals(host.DeviceType, DeviceTypes.Phone, StringComparison.OrdinalIgnoreCase);
            var badge = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(8),
                Background = isPhone
                    ? new SolidColorBrush(Color.FromArgb(40, 0x6B, 0xE3, 0xB8))
                    : _subtleFill,
                BorderBrush = _subtleBorder,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new FontIcon
                {
                    Glyph = isPhone ? PhoneGlyph : PcGlyph,
                    FontFamily = (FontFamily)Application.Current.Resources["IconFont"],
                    FontSize = 15,
                    Foreground = isPhone ? _mint : _accent,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            content.Children.Add(badge);

            var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = host.Name,
                Foreground = _textMain,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var subtitle = string.IsNullOrEmpty(host.DeviceId)
                ? host.Address
                : $"{host.Address} · {host.DeviceId}";
            text.Children.Add(new TextBlock
            {
                Text = subtitle,
                Foreground = _textDim,
                FontSize = 10,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(text, 1);
            content.Children.Add(text);
            var typeLabel = new TextBlock
            {
                Text = isPhone ? "手机" : "电脑",
                Foreground = _textDim,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(typeLabel, 2);
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(typeLabel);

            var row = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 10, 7)
            };
            row.Click += (_, _) => OpenViewer(host.Address, host.Port, host.Name);
            DeviceList.Children.Add(row);
        }
    }

    private int SelectedFps()
    {
        if (FpsCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag && int.TryParse(tag, out var fps))
        {
            return AppState.NormalizeFps(fps);
        }

        return 60;
    }

    private void FpsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUi || !_state.IsHosting)
        {
            return;
        }

        var fps = SelectedFps();
        _ = Task.Run(() =>
        {
            var ok = _state.RestartWithFps(fps, out var message);
            if (!ok)
            {
                Program.Log("restart with fps failed: " + message);
            }
        });
    }

    private void AudioToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingAudio)
        {
            return;
        }

        var enabled = AudioToggle.IsOn;
        var ok = _state.SetAudio(enabled, out var message);
        Program.Log($"audio toggle {enabled} ok={ok} {message}");
        if (!ok)
        {
            _syncingAudio = true;
            AudioToggle.IsOn = !enabled;
            _syncingAudio = false;
            _ = ShowErrorAsync("无法传输声音", message);
        }

        UpdateUi();
    }

    private async void StartVirtual_Click(object sender, RoutedEventArgs e)
    {
        StartVirtualButton.IsEnabled = false;

        if (!VirtualDisplaySession.AnyDriverInstalled && VddInstaller.HasBundledDriver)
        {
            var ask = new ContentDialog
            {
                Title = "需要安装虚拟显示驱动",
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "本机还没有虚拟显示驱动。GlassLink 可以安装随应用附带的 Virtual Display Driver（MIT 开源、已签名），安装需要管理员权限。"
                },
                PrimaryButtonText = "安装驱动",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = Root.RequestedTheme,
                XamlRoot = Content.XamlRoot
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary)
            {
                UpdateUi();
                return;
            }

            TitleStatus.Text = "正在安装虚拟显示驱动…";
            var install = await Task.Run(() =>
            {
                var ok = VddInstaller.Install(out var err);
                return (ok, err);
            });
            if (!install.ok)
            {
                await ShowErrorAsync("驱动安装失败", install.err);
                UpdateUi();
                return;
            }
        }

        TitleStatus.Text = "正在准备虚拟显示器…";
        var fps = SelectedFps();
        var result = await Task.Run(() =>
        {
            var ok = _state.StartHosting(true, fps, out var message);
            return (ok, message);
        });

        if (!result.ok)
        {
            await ShowErrorAsync("无法开始共享", result.message);
        }

        UpdateUi();
    }

    private async void Mirror_Click(object sender, RoutedEventArgs e)
    {
        StartVirtualButton.IsEnabled = false;
        TitleStatus.Text = "正在准备串流…";
        var fps = SelectedFps();
        var result = await Task.Run(() =>
        {
            var ok = _state.StartHosting(false, fps, out var message);
            return (ok, message);
        });

        if (!result.ok)
        {
            await ShowErrorAsync("无法开始共享", result.message);
        }

        UpdateUi();
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        await Task.Run(_state.StopSharing);
        UpdateUi();
    }

    private async void OpenDisplaySettings_Click(object sender, RoutedEventArgs e)
    {
        await Launcher.LaunchUriAsync(new Uri("ms-settings:display"));
    }

    private void ManualConnect_Click(object sender, RoutedEventArgs e)
    {
        var address = ManualIp.Text.Trim();
        if (string.IsNullOrWhiteSpace(address))
        {
            _ = ShowErrorAsync("信息不完整", "请输入对方设备的 IP 地址。");
            return;
        }

        var port = _state.Port;
        var portText = ManualPort.Text.Trim();
        if (portText.Length > 0 && (!int.TryParse(portText, out port) || port <= 1024 || port > 65535))
        {
            _ = ShowErrorAsync("端口无效", "端口应为 1025–65535 之间的数字，留空则使用默认 45833。");
            return;
        }

        var knownName = _state.DiscoveredHosts.FirstOrDefault(h => h.Address == address && h.Port == port)?.Name ?? address;
        OpenViewer(address, port, knownName);
    }

    private void OpenViewer(string host, int port, string name)
    {
        Program.Log($"open viewer host={host} port={port} name={name}");
        var viewer = new ViewerWindow(host, port, name);
        _viewers.Add(viewer);
        viewer.Closed += (_, _) => _viewers.Remove(viewer);
        viewer.Activate();
    }

    private async Task ShowErrorAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "知道了",
            RequestedTheme = Root.RequestedTheme,
            XamlRoot = Content.XamlRoot
        };
        await dialog.ShowAsync();
    }
}
