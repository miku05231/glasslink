using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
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
    private Brush _warn = null!;
    private const string PcGlyph = "";
    private const string PhoneGlyph = "";
    private bool _light;
    internal Action<string>? SetTrayTip { get; set; }
    internal bool AllowClose { get; set; }
    internal Action? HintToTray { get; set; }

    private bool _syncingUi;
    private string _displaySignature = string.Empty;
    private bool _syncingAudio;

    private enum UpdatePhase
    {
        Idle,
        Checking,
        UpdateAvailable,
        Downloading,
        Installing
    }

    private UpdatePhase _updatePhase = UpdatePhase.Idle;
    private UpdateInfo? _pendingUpdate;
    private int _updateTone;

    public MainWindow()
    {
        InitializeComponent();
        Title = "GlassLink";
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0);
        AppWindow.Resize(new SizeInt32((int)Math.Round(1220 * scale), (int)Math.Round(800 * scale)));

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
        _ = AutoCheckForUpdateAsync();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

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
        _textMain = new SolidColorBrush(_light ? Color.FromArgb(255, 0x10, 0x18, 0x28) : Color.FromArgb(255, 0xF4, 0xF7, 0xFF));
        _textDim = new SolidColorBrush(_light ? Color.FromArgb(255, 0x53, 0x62, 0x7B) : Color.FromArgb(255, 0xA7, 0xB4, 0xCE));
        _accent = new SolidColorBrush(_light ? Color.FromArgb(255, 0x1A, 0x60, 0xDA) : Color.FromArgb(255, 0x85, 0xB8, 0xFF));
        _subtleFill = new SolidColorBrush(_light ? Color.FromArgb(166, 0xFF, 0xFF, 0xFF) : Color.FromArgb(18, 0xFF, 0xFF, 0xFF));
        _subtleBorder = new SolidColorBrush(_light ? Color.FromArgb(230, 0xFF, 0xFF, 0xFF) : Color.FromArgb(28, 0xFF, 0xFF, 0xFF));
        _navActive = new SolidColorBrush(_light ? Color.FromArgb(42, 0x2A, 0x68, 0xFF) : Color.FromArgb(78, 0x54, 0x82, 0xFF));
        _primaryText = new SolidColorBrush(Color.FromArgb(255, 0xFF, 0xFF, 0xFF));
        _mint = new SolidColorBrush(_light ? Color.FromArgb(255, 0x0F, 0x7B, 0x5A) : Color.FromArgb(255, 0x6B, 0xE3, 0xB8));
        _warn = new SolidColorBrush(_light ? Color.FromArgb(255, 0xC4, 0x2B, 0x1C) : Color.FromArgb(255, 0xFF, 0x9A, 0xA4));
        _accentGradient = _accent;

        var themeActive = new SolidColorBrush(Color.FromArgb(255, 0x2B, 0x66, 0xFF));
        ThemeLightButton.Background = _light ? themeActive : _subtleFill;
        ThemeDarkButton.Background = _light ? _subtleFill : themeActive;
        ThemeLightButton.Foreground = _light ? _primaryText : _textMain;
        ThemeDarkButton.Foreground = _light ? _textMain : _primaryText;

        var bar = AppWindow.TitleBar;
        var fg = _light ? Color.FromArgb(255, 0x10, 0x18, 0x28) : Color.FromArgb(255, 0xF4, 0xF7, 0xFF);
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
        SetUpdateTone(_updateTone);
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
            button.Foreground = active ? _textMain : _textDim;
        }
    }

    private void UpdateUi()
    {
        TitleStatus.Text = _state.Status;
        var hosting = _state.IsHosting;
        var waiting = _state.IsWaitingForClient;
        var amber = new SolidColorBrush(Color.FromArgb(255, 0xF0, 0xA6, 0x3A));
        StatusBarState.Text = _state.Status;
        StatusBarDriver.Text = _state.DriverStatus();
        StatusBarDevice.Text = $"设备 {_state.DeviceId}";
        StatusBarClients.Text = $"{_state.Clients} 个连接";
        var tip = _state.IsHosting || _state.IsListening
            ? $"GlassLink · {_state.Status} · {_state.Clients} 个连接"
            : $"GlassLink · {_state.Status}";
        SetTrayTip?.Invoke(tip);
        StatusBarDot.Foreground = hosting ? _mint : (waiting ? amber : _textDim);
        SidebarDeviceName.Text = _state.DeviceName;
        SidebarDeviceId.Text = _state.DeviceId;
        DeviceNameText.Text = _state.DeviceName;
        DeviceIdText.Text = _state.DeviceId;
        LocalDeviceIcon.Glyph = _state.DeviceType == DeviceTypes.Phone ? PhoneGlyph : PcGlyph;
        HostDriverText.Text = _state.DriverStatus();

        HostDeviceIdText.Text = _state.DeviceId;
        HostingStateText.Text = hosting ? "正在共享" : (waiting ? "等待连接" : "未共享");
        HostingBadgeText.Text = hosting ? "正在共享" : (waiting ? "等待连接" : "未共享");
        HostStateDot.Fill = hosting ? _mint : (waiting ? amber : _textDim);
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
                FontSize = 12,
                Margin = new Thickness(10, 6, 0, 0),
                Foreground = _textDim
            });
            return;
        }

        foreach (var host in hosts)
        {
            var content = new Grid { ColumnSpacing = 10 };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var isPhone = string.Equals(host.DeviceType, DeviceTypes.Phone, StringComparison.OrdinalIgnoreCase);
            var badge = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(10),
                Background = isPhone
                    ? new SolidColorBrush(_light ? Color.FromArgb(40, 0x64, 0x55, 0xE8) : Color.FromArgb(58, 0x7C, 0x6C, 0xFF))
                    : new SolidColorBrush(_light ? Color.FromArgb(36, 0x2B, 0x66, 0xFF) : Color.FromArgb(54, 0x4B, 0x9B, 0xFF)),
                BorderBrush = _subtleBorder,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new FontIcon
                {
                    Glyph = isPhone ? PhoneGlyph : PcGlyph,
                    FontFamily = (FontFamily)Application.Current.Resources["IconFont"],
                    FontSize = 15,
                    Foreground = isPhone
                        ? new SolidColorBrush(_light ? Color.FromArgb(255, 0x5B, 0x4B, 0xE8) : Color.FromArgb(255, 0xB8, 0xA6, 0xFF))
                        : _accent,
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
                FontWeight = FontWeights.SemiBold,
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
            content.Children.Add(typeLabel);

            var row = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(9, 7, 9, 7)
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

    private async Task AutoCheckForUpdateAsync()
    {
        try
        {
            await Task.Delay(1200);
            if (_updatePhase != UpdatePhase.Idle)
            {
                return;
            }

            await CheckForUpdateAsync(manual: false);
        }
        catch (Exception ex)
        {
            Program.Log("auto update check failed: " + ex.Message);
        }
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_updatePhase == UpdatePhase.UpdateAvailable && _pendingUpdate != null)
        {
            await DownloadAndInstallAsync(_pendingUpdate);
            return;
        }

        if (_updatePhase != UpdatePhase.Idle)
        {
            return;
        }

        await CheckForUpdateAsync(manual: true);
    }

    private async Task CheckForUpdateAsync(bool manual)
    {
        if (_updatePhase == UpdatePhase.Checking)
        {
            return;
        }

        _updatePhase = UpdatePhase.Checking;
        UpdateButton.IsEnabled = false;
        if (manual)
        {
            UpdateStatusText.Text = "正在检查更新…";
            SetUpdateTone(0);
        }

        try
        {
            var update = await AppUpdater.CheckForUpdateAsync();
            if (update != null)
            {
                _pendingUpdate = update;
                _updatePhase = UpdatePhase.UpdateAvailable;
                UpdateStatusText.Text = $"发现新版本 {update.DisplayVersion}";
                SetUpdateTone(1);
                UpdateButton.Content = "下载并安装";
                UpdateButton.IsEnabled = true;
                Program.Log($"update available tag={update.TagName} asset={update.Asset.Name}");
                return;
            }

            _pendingUpdate = null;
            _updatePhase = UpdatePhase.Idle;
            UpdateStatusText.Text = "已是最新版本";
            SetUpdateTone(0);
            UpdateButton.Content = "检查更新";
            UpdateButton.IsEnabled = true;
            Program.Log("update check: up to date " + AppUpdater.CurrentVersionText);
        }
        catch (Exception ex)
        {
            Program.Log("update check failed: " + ex.Message);
            _pendingUpdate = null;
            _updatePhase = UpdatePhase.Idle;
            if (manual)
            {
                UpdateStatusText.Text = "检查更新失败：" + (ex is AppUpdateException ? ex.Message : "发生未知错误，请稍后重试。");
                SetUpdateTone(2);
            }
            else
            {
                UpdateStatusText.Text = "尚未检查更新";
                SetUpdateTone(0);
            }

            UpdateButton.Content = "检查更新";
            UpdateButton.IsEnabled = true;
        }
    }

    private async Task DownloadAndInstallAsync(UpdateInfo update)
    {
        if (_updatePhase is UpdatePhase.Downloading or UpdatePhase.Installing)
        {
            return;
        }

        _updatePhase = UpdatePhase.Downloading;
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "正在下载…";
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.IsIndeterminate = false;
        UpdateProgress.Value = 0;
        UpdateStatusText.Text = $"正在下载 {update.DisplayVersion}…";
        SetUpdateTone(0);

        var progress = new Progress<UpdateDownloadProgress>(p => OnUi(() => ApplyDownloadProgress(update, p)));
        try
        {
            var path = await AppUpdater.DownloadAssetAsync(update, progress);
            _updatePhase = UpdatePhase.Installing;
            UpdateProgress.Value = 100;
            UpdateStatusText.Text = $"下载完成（{update.DisplayVersion}），正在安装并重启…";
            SetUpdateTone(1);
            Program.Log("update downloaded " + path);

            AppUpdater.LaunchInstaller(path, Environment.ProcessId);
            await Task.Delay(500);

            AllowClose = true;
            Close();
            Application.Current.Exit();
        }
        catch (Exception ex)
        {
            Program.Log("update download failed: " + ex.Message);
            _updatePhase = UpdatePhase.UpdateAvailable;
            UpdateProgress.Visibility = Visibility.Collapsed;
            UpdateProgress.IsIndeterminate = false;
            UpdateStatusText.Text = "更新失败：" + (ex is AppUpdateException ? ex.Message : "发生未知错误，请稍后重试。");
            SetUpdateTone(2);
            UpdateButton.Content = "重试下载";
            UpdateButton.IsEnabled = true;
        }
    }

    private void ApplyDownloadProgress(UpdateInfo update, UpdateDownloadProgress progress)
    {
        if (_updatePhase != UpdatePhase.Downloading)
        {
            return;
        }

        if (progress.Percent is double percent)
        {
            UpdateProgress.IsIndeterminate = false;
            UpdateProgress.Value = percent;
            UpdateStatusText.Text = $"正在下载 {update.DisplayVersion}… {percent:0}%";
            return;
        }

        UpdateProgress.IsIndeterminate = true;
        UpdateStatusText.Text = $"正在下载 {update.DisplayVersion}… {FormatBytes(progress.Bytes)}";
    }

    private void OnUi(Action action)
    {
        if (_dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        _dispatcher.TryEnqueue(() => action());
    }

    private static string FormatBytes(long bytes)
    {
        return bytes >= 1048576
            ? $"{bytes / 1048576.0:0.0} MB"
            : $"{bytes / 1024.0:0.0} KB";
    }

    private void SetUpdateTone(int tone)
    {
        _updateTone = tone;
        UpdateStatusText.Foreground = tone == 2 ? _warn : (tone == 1 ? _accent : _textDim);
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
