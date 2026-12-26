using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private bool showDongleTutorial;
    private bool showSettingsStandalone;
    private DotLoadingIndicator? gateLoading;
    private TextBlock? gateLoadingText;

    private void RenderConnectionGate()
    {
        GateContent.Children.Clear();
        gateLoading = null;
        gateLoadingText = null;
        GateHeading.Text = T("DualSense无线控制器尚未连接。").Replace("DualSense", "DualSense®", StringComparison.Ordinal);
        if (gateNotice is { } message)
        {
            if (busy && message.Severity == InfoBarSeverity.Informational && message.Message.Length == 0)
            {
                gateLoading = CreateLoadingIndicator(24);
                gateLoading.IsActive = true;
                gateLoadingText = Secondary(message.Title);
                var status = LoadingStatusRow(gateLoading, gateLoadingText);
                status.Padding = new Thickness(8);
                GateContent.Children.Add(status);
            }
            else
                GateContent.Children.Add(new InfoBar { Title = T(message.Title), Message = T(message.Message), Severity = message.Severity,
                    IsOpen = true, IsClosable = false });
        }

        var options = new StackPanel { Spacing = 8 };
        options.Children.Add(Card("USB 直连", ConnectionText(ConnectionKind.Usb), "\uE88E",
            Button("查找并连接", async (_, _) => await ChooseConnectionAsync(ConnectionKind.Usb))));
        options.Children.Add(Card("DS5 Dongle", ConnectionText(ConnectionKind.Dongle), "\uE968",
            Button("查找并连接", async (_, _) => await ChooseConnectionAsync(ConnectionKind.Dongle)),
            DongleConnectionGuide, () => { showDongleTutorial = true; RenderPage(); }));
        options.Children.Add(Card("Windows 蓝牙", ConnectionText(ConnectionKind.Bluetooth), "\uE702",
            Button("查找并连接", async (_, _) => await ChooseConnectionAsync(ConnectionKind.Bluetooth))));
        if (selectedConnection is ConnectionKind kind && devices.Count > 1)
        {
            var choices = devices.Select((device, index) => new SettingChoice(index, $"{device.Model} · {index + 1}"));
            ComboBox picker = Choice("选择设备", choices, 0);
            var selection = new StackPanel { Spacing = 8 };
            selection.Children.Add(picker);
            selection.Children.Add(Button("连接", async (_, _) =>
            {
                if (picker.SelectedItem is SettingChoice choice)
                {
                    HidInterface selected = devices[choice.Value];
                    await RunAsync("正在连接手柄…", async () =>
                    {
                        var present = await Task.Run(WindowsHid.Enumerate);
                        HidInterface? device = present.FirstOrDefault(item =>
                            item.Path.Equals(selected.Path, StringComparison.OrdinalIgnoreCase));
                        if (device is null)
                        {
                            devices = await Task.Run(() => ConnectionCandidates(present, kind));
                            Notify("设备已离线", "请重新连接手柄后再查找。", InfoBarSeverity.Warning);
                            return;
                        }
                        if (kind == ConnectionKind.Usb && (device.IsDongle ||
                            await Task.Run(() => DongleSession.RespondsToFirmwareQuery(device))))
                        {
                            Notify("未找到设备", "此设备是 DS5Dongle。请使用 DS5Dongle 入口重新查找。", InfoBarSeverity.Warning);
                            return;
                        }
                        await StartControllerSessionAsync(device, kind);
                    });
                }
            }, accent: true));
            options.Children.Add(Card("选择设备", null, "\uE8B7", selection));
        }
        GroupSettingRows(options);
        GateContent.Children.Add(new ContentControl { Content = options, HorizontalContentAlignment = HorizontalAlignment.Stretch, IsEnabled = !busy });
        var games = Button("打开游戏库", (_, _) => { showGameLibraryStandalone = true; RenderPage(); });
        games.IsEnabled = !busy;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right };
        var settings = Button("设置", (_, _) =>
        {
            showSettingsStandalone = true;
            page = "app";
            Notice.IsOpen = false;
            RenderPage();
            PageScroll.ChangeView(null, 0, null, true);
        });
        settings.IsEnabled = !busy;
        actions.Children.Add(settings);
        actions.Children.Add(games);
        GateContent.Children.Add(actions);
        GateContent.Children.Add(CreateTrademarkNotice());
    }

    private async Task ChooseConnectionAsync(ConnectionKind kind) => await RunAsync("正在查找设备…", async () =>
    {
        selectedConnection = kind;
        devices = [];
        devices = await Task.Run(() => ConnectionCandidates(WindowsHid.Enumerate(), kind));
        if (devices.Count == 1)
            await StartControllerSessionAsync(devices[0], kind);
        else if (devices.Count > 1)
            gateNotice = null;
        else
            Notify("未找到设备", kind switch
            {
                ConnectionKind.Dongle => "确认手柄与适配器已通过蓝牙连接，再刷新列表。",
                ConnectionKind.Bluetooth => "请先在 Windows 蓝牙设置中配对并连接手柄。",
                _ => "未找到直连的 DualSense。检查 USB 数据线后再查找。"
            }, InfoBarSeverity.Warning);
    });

    private static HidInterface[] ConnectionCandidates(IReadOnlyList<HidInterface> found, ConnectionKind kind)
    {
        if (kind == ConnectionKind.Bluetooth)
            return found.Where(device => device.IsBluetooth).ToArray();

        var wired = found.Where(device => !device.IsBluetooth).ToArray();
        var matches = wired.Where(device => (device.IsDongle || DongleSession.RespondsToFirmwareQuery(device))
            == (kind == ConnectionKind.Dongle)).ToArray();
        // A firmware whose descriptor changes can still attempt the actual F8/F7 handshake.
        return kind == ConnectionKind.Dongle && matches.Length == 0 ? wired : matches;
    }

    private async Task StartControllerSessionAsync(HidInterface device, ConnectionKind kind)
    {
        Notify("正在连接手柄…", "", InfoBarSeverity.Informational);
        if (gateLoadingText is not null)
            gateLoadingText.Text = T("正在连接手柄…");
        var connected = await Task.Run(() => ControllerSession.Connect(device, kind));
        if (windowClosed)
            return;
        session = connected;
        showGameLibraryStandalone = false;
        showSettingsStandalone = false;
        status = null;
        gateNotice = null;
        page = "device";
        SelectPage(DevicePage);
        Notice.IsOpen = false;
        if (connected.Dongle is not null)
            statusTimer.Start();
        StartBatteryMonitoring();
        StartVirtualController();
        StartAudioVibration();
        SyncInputMonitor();
    }

    private void UpdateConnectionLabel()
    {
        string status = session is null ? T("未连接")
            : T(session.Kind == ConnectionKind.Usb ? "透过USB连接" : "透过Bluetooth连接");
        if (SidebarConnectionText.Content is not FrameworkElement { Tag: string previous } || previous != status)
            SidebarConnectionText.Content = ScrollLabel(status);
        ToolTipService.SetToolTip(SidebarConnection, status);
        AutomationProperties.SetName(SidebarConnection, status);
    }

    private async Task PowerOffAsync()
    {
        if (session is not ControllerSession current || busy || dialogOpen)
            return;
        if (!current.CanPowerOff)
        {
            Notify("当前连接方式无法通过软件关闭手柄", current.Kind switch
            {
                ConnectionKind.Usb => "请拔下 USB 电缆，再长按 PS 键关闭手柄。",
                ConnectionKind.Dongle => "该 DS5Dongle 固件没有关机指令。请长按 PS 键关闭手柄。",
                _ => "Windows 未提供手柄的蓝牙地址。请长按 PS 键关闭手柄。"
            }, InfoBarSeverity.Informational);
            return;
        }
        if (!await ConfirmAsync("关闭 DualSense 控制器？", "Windows 将断开手柄的蓝牙连接。", "关闭控制器", destructive: true))
            return;

        await RunAsync("正在关闭 DualSense 控制器…", async () =>
        {
            await RestoreLightAsync();
            await Task.Run(() => BluetoothPower.Disconnect(current.Device.BluetoothAddress));
            Disconnect();
            Notify("已断开手柄蓝牙连接", "", InfoBarSeverity.Informational);
        });
    }

    private static FrameworkElement ScrollLabel(string value)
    {
        var transform = new TranslateTransform();
        var label = new TextBlock { Text = value, RenderTransform = transform };
        var canvas = new Canvas { Width = 144, Height = 23, Tag = value };
        canvas.Clip = new RectangleGeometry { Rect = new Rect(0, 0, canvas.Width, canvas.Height) };
        canvas.Children.Add(label);
        Storyboard? animation = null;
        canvas.Loaded += (_, _) =>
        {
            label.Measure(new Size(double.PositiveInfinity, canvas.Height));
            double distance = label.DesiredSize.Width - canvas.Width;
            if (distance <= 0)
                return;
            var movement = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, EnableDependentAnimation = true };
            TimeSpan travel = TimeSpan.FromSeconds(Math.Max(1, distance / 28));
            movement.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(1), Value = 0 });
            movement.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(1) + travel, Value = -distance });
            movement.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(2) + travel, Value = -distance });
            movement.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(2) + 2 * travel, Value = 0 });
            Storyboard.SetTarget(movement, transform);
            Storyboard.SetTargetProperty(movement, "X");
            animation = new Storyboard();
            animation.Children.Add(movement);
            animation.Begin();
        };
        canvas.Unloaded += (_, _) => animation?.Stop();
        return canvas;
    }

    private static string ConnectionText(ConnectionKind kind) => kind switch
    {
        ConnectionKind.Usb => "透过USB电缆直接与您的PC建立连接",
        ConnectionKind.Dongle => "透过DS5 Dongle 使用Bluetooth与您的PC建立连接",
        _ => "使用Bluetooth直接与您的PC建立连接"
    };

    private void RenderDongleTutorial()
    {
        string[] steps =
        [
            "准备好 Raspberry Pi Pico 2W。",
            "下载适用于 Raspberry Pi Pico 2W 的 .uf2 固件。",
            "按住 Raspberry Pi Pico 2W 上的 BOOTSEL 键，再将它连接到电脑。它会显示为一个驱动器。",
            "将 .uf2 文件复制到驱动器的根目录。",
            "确保 DualSense 的玩家指示灯已熄灭。若指示灯亮起，长按 PS 键直至熄灭。拔下手柄的 USB 电缆。",
            "同时长按创建键和 PS 键，直到光条开始闪烁。",
            "将 DualSense 控制器靠近 Raspberry Pi Pico 2W。",
            "等到 Raspberry Pi Pico 2W 的指示灯常亮，DualSense 的光条停止闪烁。"
        ];
        for (int i = 0; i < steps.Length; i++)
        {
            PageContent.Children.Add(Secondary($"{i + 1}. {T(steps[i])}"));
            if (i == 1)
                PageContent.Children.Add(SourceLink("下载 DS5Dongle v0.8.0 固件", "https://github.com/awalol/DS5Dongle/releases/tag/v0.8.0"));
            if (i == 5)
                PageContent.Children.Add(PairingDiagram());
        }
    }

    private static Viewbox PairingDiagram()
    {
        const double width = 330;
        const double height = 264;
        var canvas = new Canvas { Width = width, Height = height, IsHitTestVisible = false };
        canvas.Children.Add(ControllerArtwork(false, width, height));
        var points = ControllerHotspots(false, width, height).ToArray();
        var red = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 205, 39, 55));
        Mark(points[16].X, points[16].Y, 17, 22);
        Mark(points[20].X, points[20].Y, 27, 25);
        Mark(width / 2, height * .45, 148, 9);
        var drawing = new Viewbox { Child = canvas, MaxHeight = 230, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(drawing, T("创建键、PS 键和光条"));
        return drawing;

        void Mark(double centerX, double centerY, double w, double h)
        {
            var marker = new Rectangle { Width = w, Height = h, RadiusX = h / 2, RadiusY = h / 2, Stroke = red, StrokeThickness = 2 };
            Canvas.SetLeft(marker, centerX - w / 2);
            Canvas.SetTop(marker, centerY - h / 2);
            canvas.Children.Add(marker);
        }
    }
}
