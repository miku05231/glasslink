using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GlassLink.Core.Net;
using GlassLink.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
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
        Closed += (_, _) =>
        {
            _state.Dispose();
            foreach (var viewer in _viewers.ToArray())
            {
                viewer.Close();
            }
        };

        ShowPanel("home");
        UpdateUi();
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
                ? new SolidColorBrush(Color.FromArgb(28, 255, 255, 255))
                : new SolidColorBrush(Colors.Transparent);
        }
    }

    private void CopyPin_Click(object sender, RoutedEventArgs e)
    {
        if (!_state.IsHosting && !_state.IsListening)
        {
            return;
        }

        try
        {
            var package = new DataPackage();
            package.SetText(_state.Pin);
            Clipboard.SetContent(package);
            TitleStatus.Text = "识别码已复制";
        }
        catch (Exception ex)
        {
            Program.Log("copy pin failed: " + ex.Message);
        }
    }

    private void UpdateUi()
    {
        TitleStatus.Text = _state.Status;
        var pinReady = _state.IsHosting || _state.IsListening;
        SidebarPin.Text = pinReady ? _state.Pin : "—";
        var driver = _state.DriverStatus();
        DriverText.Text = driver;
        HostDriverText.Text = driver;

        var hosting = _state.IsHosting;
        PinPanel.Visibility = Visibility.Visible;
        PinText.Text = pinReady ? _state.Pin : "未开启";
        PinText.FontSize = pinReady ? 40 : 22;
        PinText.Foreground = pinReady
            ? (Brush)Application.Current.Resources["AccentBrush"]
            : (Brush)Application.Current.Resources["TextDimBrush"];
        CopyPinButton.IsEnabled = pinReady;
        HostPinText.Text = hosting ? _state.Pin : "—";
        HostingStateText.Text = hosting ? "正在共享" : "未共享";
        StreamInfoText.Text = hosting
            ? $"{_state.Host.Width}×{_state.Host.Height}@{_state.Host.Fps}"
            : "—";
        ClientCountText.Text = $"{_state.Clients} 个连接";
        HostClientsText.Text = _state.Clients.ToString();
        HostResText.Text = hosting ? $"{_state.Host.Width}×{_state.Host.Height}" : "—";
        HostStatusText.Text = _state.Status;
        HostErrorText.Text = _state.LastError ?? string.Empty;
        StartVirtualButton.IsEnabled = _state.Host.Monitor?.IsVirtualParsec != true;

        _syncingUi = true;
        try
        {
            RemoteControlSwitch.IsOn = _state.AllowRemoteControl;
            RemoteControlHint.Text = _state.AllowRemoteControl
                ? (_state.IsListening ? $"正在监听 · 配对码 {_state.Pin}" : "已开启，尚未开始监听")
                : "当前：未监听";
            HostDisplayCombo.IsEnabled = hosting;
            SyncHostDisplayCombo();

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
            $"{d.GdiDeviceName}:{d.Rect.Width}x{d.Rect.Height}:{d.IsPrimary}:{d.IsVirtualParsec}"));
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

                if (monitor.IsVirtualParsec)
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
        DiscoveryHint.Text = hosts.Length == 0 ? "正在搜索…" : $"发现 {hosts.Length} 台";

        foreach (var host in hosts)
        {
            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16, 14, 16, 14)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(36, 100, 210, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = string.IsNullOrEmpty(host.Name) ? "PC" : host.Name[..1].ToUpperInvariant(),
                    Foreground = (Brush)Application.Current.Resources["TextMainBrush"],
                    FontSize = 17,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Grid.SetColumn(badge, 0);
            grid.Children.Add(badge);

            var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = host.Name,
                Foreground = (Brush)Application.Current.Resources["TextMainBrush"],
                FontSize = 14,
                FontWeight = FontWeights.SemiBold
            });
            text.Children.Add(new TextBlock
            {
                Text = $"{host.Address}:{host.Port} · Windows 主机",
                Foreground = (Brush)Application.Current.Resources["TextDimBrush"],
                FontSize = 11
            });

            var connect = new Button
            {
                Content = "连接",
                Style = (Style)Application.Current.Resources["PrimaryButtonStyle"],
                VerticalAlignment = VerticalAlignment.Center
            };
            connect.Click += async (_, _) => await ShowPinDialogAsync(host);
            Grid.SetColumn(connect, 2);

            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            grid.Children.Add(connect);
            row.Child = grid;
            DeviceList.Children.Add(row);
        }

        if (hosts.Length == 0)
        {
            DeviceList.Children.Add(new TextBlock
            {
                Text = "未发现主机。请确认电脑已开启共享，并处于同一局域网。",
                Foreground = (Brush)Application.Current.Resources["TextDimBrush"],
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }
    }

    private async Task ShowPinDialogAsync(DiscoveredHost host)
    {
        var pinBox = new TextBox
        {
            PlaceholderText = "6 位配对码",
            MaxLength = 6
        };

        var dialog = new ContentDialog
        {
            Title = $"连接 {host.Name}",
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = "在电脑主机上查看 6 位配对码并输入。",
                        Foreground = (Brush)Application.Current.Resources["TextDimBrush"],
                        TextWrapping = TextWrapping.Wrap
                    },
                    pinBox
                }
            },
            PrimaryButtonText = "连接",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && pinBox.Text.Trim().Length >= 4)
        {
            OpenViewer(host.Address, host.Port, pinBox.Text.Trim());
        }
    }

    private int SelectedFps() => FpsCombo.SelectedIndex == 1 ? 144 : 60;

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
        var result = await Task.Run(() =>
        {
            var ok = _state.StartHosting(false, 60, out var message);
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
        var pin = ManualPin.Password.Trim();
        if (string.IsNullOrWhiteSpace(address) || pin.Length < 4)
        {
            _ = ShowErrorAsync("信息不完整", "请输入电脑 IP 和 6 位配对码。");
            return;
        }

        OpenViewer(address, _state.Port, pin);
    }

    private void OpenViewer(string host, int port, string pin)
    {
        var viewer = new ViewerWindow(host, port, pin);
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
            XamlRoot = Content.XamlRoot
        };
        await dialog.ShowAsync();
    }
}
