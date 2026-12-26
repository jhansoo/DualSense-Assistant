using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private IReadOnlyList<HidInterface> devices = [];
    private ControllerSession? session;
    private DeviceStatus? status;
    private Task<DeviceStatus?>? statusRequest;
    private StackPanel? signalBars;
    private TextBlock? micText;
    private TextBlock? speakerText;
    private string page = "device";
    private string busyText = "";
    private ConnectionKind? selectedConnection;
    private (string Title, string Message, InfoBarSeverity Severity)? gateNotice;
    private bool busy;
    private bool dialogOpen;
    private bool windowClosed;
    private const string DongleConnectionGuide = "如何使用DS5 Dongle建立连接";
    private const string DongleOnly = "只有使用透过 DS5 Dongle 建立的 Bluetooth 连接才可以使用这些功能。";
    private const string UsbOrDongleOnly = "只有使用 USB 电缆或者透过 DS5 Dongle 建立的 Bluetooth 连接才可以使用这些功能。";

    public MainWindow()
    {
        L10n.Select(preferences.Language);
        InitializeComponent();
        TrackPadInputSource(Root, true);
        PadFooter.SizeChanged += (_, _) => RefreshPadHints();
        string icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico");
        if (File.Exists(icon))
            AppWindow.SetIcon(icon);
        ExtendsContentIntoTitleBar = true;
        InitializeGalaxyShell();
        InitializeExtras();
        SidebarConnection.RightTapped += (_, args) =>
        {
            if (session is null || busy)
                return;
            var menu = new MenuFlyout();
            var disconnect = new MenuFlyoutItem { Text = T("断开连接") };
            disconnect.Click += async (_, _) => await DisconnectAsync();
            menu.Items.Add(disconnect);
            var powerOff = new MenuFlyoutItem { Text = T("关闭 DualSense 控制器") };
            powerOff.Click += async (_, _) => await PowerOffAsync();
            menu.Items.Add(powerOff);
            menu.ShowAt(SidebarConnection, new FlyoutShowOptions { Position = args.GetPosition(SidebarConnection) });
            args.Handled = true;
        };
        LocalizeShell();
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new SizeInt32(Math.Min(1120, workArea.Width), Math.Min(790, workArea.Height)));
        SelectPage(DevicePage);
        statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
        Closed += (_, _) =>
        {
            windowClosed = true;
            statusTimer.Stop();
            CloseExtras();
        };
        RenderPage();
    }

    private void OnPageViewportSizeChanged(object sender, SizeChangedEventArgs args) => SetPageWidth(args.NewSize.Width);

    private void SetPageWidth(double viewportWidth)
    {
        if (viewportWidth > 0)
        {
            string currentPage = session is not null || showSettingsStandalone ? page : showDongleTutorial ? "tutorial" : "games";
            PageLayout.Width = Math.Min(viewportWidth, currentPage switch
            {
                "games" => 1440, "remap" or "debug" => 1320, "tutorial" => 850, _ => 980
            });
            PageTitle.FontSize = viewportWidth < 485 ? 21 : 25;
        }
    }

    private void RenderPage()
    {
        bool connected = session is not null;
        bool standalone = !connected && (showDongleTutorial || showGameLibraryStandalone || showSettingsStandalone);
        NavigationShell.Visibility = VisibilityFor(connected || standalone);
        SideRail.Visibility = VisibilityFor(connected);
        PreparePadPage();
        DeviceOverview.Visibility = VisibilityFor(connected && page == "device");
        ConnectionGate.Visibility = VisibilityFor(!connected && !standalone);
        TitleLanguageButton.Visibility = ConnectionGate.Visibility;
        bool licenses = (connected || showSettingsStandalone) && page == "licenses";
        WorkspaceBack.Visibility = VisibilityFor(standalone && !licenses);
        WorkspaceBack.Content = T("返回连接");
        LicenseBack.Visibility = VisibilityFor(licenses);
        HomeSearch.Visibility = VisibilityFor(connected && page == "device");
        Notice.Visibility = VisibilityFor((connected || showSettingsStandalone) && !licenses);
        GameActions.Content = null;
        PageContent.Children.Clear();
        featureAnchors.Clear();
        signalBars = null;
        micText = speakerText = null;
        SetPageWidth(PageScroll.ActualWidth);
        if (!connected)
        {
            if (!standalone)
                RenderConnectionGate();
            else if (showSettingsStandalone)
            {
                PageTitle.Text = T(licenses ? "开源许可证" : "设置");
                if (licenses)
                    RenderLicenses();
                else
                {
                    RenderAppSettings();
                    GroupSettingRows(PageContent);
                }
            }
            else
            {
                PageTitle.Text = T(showDongleTutorial ? DongleConnectionGuide : "游戏库");
                if (showDongleTutorial)
                    RenderDongleTutorial();
                else
                    RenderGameLibrary();
                PageScroll.ChangeView(null, 0, null, true);
            }
            UpdateActions();
            return;
        }
        bool hasDongle = session?.Dongle is not null;
        foreach (var item in new[] { AudioPage, PowerPage, RemapPage, ShortcutsPage })
            SetAvailability(item, hasDongle, DongleOnly);
        SetAvailability(LightingPage, session!.HasOutput, "此设备没有兼容的手柄输出接口。");
        UpdateConnectionLabel();
        PageTitle.Text = T(page switch
        {
            "audio" => "反馈与音频",
            "games" => "游戏库",
            "performance" => "性能与电源",
            "remap" => "按键映射",
            "shortcuts" => "快捷键",
            "extra" => "电池",
            "lighting" => "光条",
            "debug" => "调试",
            "mouse" => "触摸板",
            "compatibility" => "兼容性",
            "audio-vibration" => "体感音乐",
            "app" => "设置",
            "licenses" => "开源许可证",
            _ => "Home"
        });

        if (page == "device")
            RenderDevice();
        else if (page == "games")
            RenderGameLibrary();
        else if (page == "app")
            RenderAppSettings();
        else if (page == "licenses")
            RenderLicenses();
        else if (page == "extra")
            RenderBatterySettings();
        else if (page == "lighting")
            RenderCustomLightbar();
        else if (page == "debug")
            RenderDiagnostics();
        else if (page == "mouse")
            RenderMouseSettings();
        else if (page == "compatibility")
            RenderCompatibility();
        else if (page == "audio-vibration")
            RenderAudioVibration();
        else if (page == "remap")
            RenderControllerMap(session?.Dongle);
        else if (session?.Dongle is DongleSession current)
        {
            if (page == "audio")
                RenderAudio(current.Draft.Config, current.Layout);
            else if (page == "performance")
                RenderPerformance(current.Draft.Config, current.Layout);
            else if (page == "shortcuts")
                RenderShortcuts(current);
        }
        GroupSettingRows(PageContent);
        UpdateActions();
    }

    private void RenderDevice()
    {
        if (session is not ControllerSession currentSession)
            return;
        RenderDeviceOverview(currentSession);
        PageContent.Children.Add(Card("网页配置工具", "使用 Chrome、Edge 或其他 Chromium 浏览器打开上游网页驱动。", "\uE774",
            Button("打开网页", (_, _) => OpenWebConfiguration())));
        PageContent.Children.Add(CreateQuadAudioCard(currentSession));
        if (currentSession.Kind == ConnectionKind.Bluetooth)
        {
            var audioUnavailable = Card("USB 音频和 HD 触觉反馈", null, "\uE767", Readout("N/A"));
            SetAvailability(audioUnavailable, false, UsbOrDongleOnly);
            PageContent.Children.Add(audioUnavailable);
        }
        if (currentSession.Dongle is not DongleSession current)
            return;
        Section("DS5 Dongle 状态");
        PageContent.Children.Add(Card("固件版本", null, "\uE946", Readout(current.Version)));
        signalBars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 3; i++)
            signalBars.Children.Add(new Rectangle { Width = 5, Height = 7 + i * 5, RadiusX = 1, RadiusY = 1,
                Fill = accent, VerticalAlignment = VerticalAlignment.Bottom });
        micText = Readout("—");
        speakerText = Readout("—");
        PageContent.Children.Add(Card("蓝牙信号", null, "\uE968", signalBars));
        PageContent.Children.Add(Card("麦克风", null, "\uE720", micText));
        PageContent.Children.Add(Card("扬声器与耳机", null, "\uE767", speakerText));
        RefreshStatusText();

        Section("设备操作");
        var reconnect = Button("重连 USB…", async (_, _) => await ReconnectAsync());
        PageContent.Children.Add(Card("重新枚举 USB 设备", "更改轮询率、设备模式或 USB 标识等设置后，重连可使其生效。",
            "\uE72C", reconnect));
    }

    private async Task DisconnectAsync()
    {
        if (session is null)
            return;
        string message = session.Dongle?.HasDraft == true ? "断开设置会话将清除本地草稿。"
            : "DualSense控制器可能仍与Windows连接并由Windows管理。";
        if (busy || dialogOpen || !await ConfirmAsync("断开连接？", message, "断开连接"))
            return;
        await RunAsync("正在关闭设置会话…", async () =>
        {
            await RestoreLightAsync();
            Disconnect();
            Notify("设置会话已关闭", "DualSense控制器可能仍与Windows连接并由Windows管理。", InfoBarSeverity.Informational);
        });
    }

    private void Disconnect(bool showNotification = true)
    {
        var previous = session;
        int? percent = battery?.Percent;
        statusTimer.Stop();
        StopDiagnostics();
        StopInputMonitor();
        StopMouseSimulation();
        audioVibrationCancellation?.Cancel();
        StopVirtualController();
        ResetBatteryMonitoring();
        session = null;
        devices = [];
        selectedConnection = null;
        status = null;
        if (showNotification && previous is not null && preferences.Battery.DisconnectPopup && !windowClosed)
            ShowBatteryReminder(previous, percent, BatteryEvent.Disconnected);
    }

    private async Task ReconnectAsync()
    {
        if (session?.Dongle is not DongleSession current || busy)
            return;
        if (current.HasDraft)
        {
            Notify("还有未应用的更改", "先应用或重新读取，再重连 USB。", InfoBarSeverity.Warning);
            return;
        }
        if (!await ConfirmAsync("重连 USB？", "当前手柄和 USB 音频将短暂中断，设备回来后请重新连接设置会话。", "重连 USB"))
            return;

        await RunAsync("正在重连 USB…", async () =>
        {
            await RestoreLightAsync();
            await Task.Run(current.ReconnectUsb);
            Disconnect(showNotification: false);
            await Task.Delay(1200);
            Notify("已发送 USB 重连命令", "设备出现在列表后可重新连接。", InfoBarSeverity.Informational);
        });
    }

    private async void OnApply(object sender, RoutedEventArgs args) => await ApplyAsync(save: false);

    private async void OnSave(object sender, RoutedEventArgs args) => await ApplyAsync(save: true);

    private async Task ApplyAsync(bool save)
    {
        if (session?.Dongle is not DongleSession current)
            return;
        await RunAsync(save ? "正在应用并写入闪存…" : "正在应用更改…", async () =>
        {
            bool adjusted = await Task.Run(() => current.Apply(save));
            string title = save ? "闪存保存命令已发送" : "已应用更改";
            string message = T(adjusted ? "固件调整了部分设置，页面已更新为设备回读值。" : "页面已更新为设备回读值。");
            if (current.NeedsReconnect)
                message += " " + T("与 USB 有关的设置需要在设备页重连后生效。");
            Notify(title, message, adjusted ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        });
    }

    private async void OnReload(object sender, RoutedEventArgs args)
    {
        if (session?.Dongle is not DongleSession current)
            return;
        if (current.HasDraft && !await ConfirmAsync("重新读取设备？", "未应用的草稿将被设备当前设置替换。", "重新读取"))
            return;
        await RunAsync("正在读取设备设置…", async () =>
        {
            await Task.Run(current.Reload);
            Notify("已读取设备设置", "", InfoBarSeverity.Success);
        });
    }

    private async Task RunAsync(string operation, Func<Task> action)
    {
        if (busy || windowClosed)
            return;
        busy = true;
        busyText = operation;
        if (session is null)
            Notify(operation, "", InfoBarSeverity.Informational);
        else
            Notice.IsOpen = false;
        UpdateActions();
        if (session is null)
            RenderConnectionGate();
        // The action may connect or disconnect the device and replace this whole view.
        var indicator = session is null ? gateLoading : ActionBar.Visibility == Visibility.Visible
            ? OperationLoading.Content as DotLoadingIndicator : pageOperationLoading;
        try
        {
            await StopPreviewAsync();
            if (statusRequest is Task<DeviceStatus?> pending)
            {
                try { await pending; }
                catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
            }
            if (batteryWork is Task batteryPending)
                await batteryPending;
            if (lightWork is Task lightPending)
                await lightPending;
            await action();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
        {
            if (error is HidException { DeviceRemoved: true } && session is not null)
                MarkOffline();
            else
                Notify("设备操作未完成", error.Message, InfoBarSeverity.Error);
        }
        finally
        {
            if (!windowClosed && indicator is not null)
            {
                await indicator.WaitForMinimumAsync();
                if (!windowClosed)
                    indicator.IsActive = false;
            }
            busy = false;
            if (!windowClosed)
                RenderPage();
        }
        if (!windowClosed)
        {
            await RefreshStatusAsync();
            await OfferUpstreamUpdateAsync();
        }
    }

    private async Task RefreshStatusAsync()
    {
        if (busy || dialogOpen || windowClosed || statusRequest is not null || lightWork is not null || session?.Dongle is not DongleSession current)
            return;
        statusRequest = Task.Run(current.ReadStatus);
        try
        {
            status = await statusRequest;
            RefreshStatusText();
        }
        catch (HidException error) when (error.DeviceRemoved)
        {
            MarkOffline();
            if (!windowClosed && !busy)
                RenderPage();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
        {
            status = null;
            RefreshStatusText();
        }
        finally { statusRequest = null; }
    }

    private void MarkOffline()
    {
        Disconnect();
        if (!windowClosed)
            Notify("设备已离线", "请重新连接手柄后再查找。", InfoBarSeverity.Warning);
    }

    private void RefreshStatusText()
    {
        if (signalBars is not null)
        {
            int? dbm = status?.Signal;
            int strength = dbm switch { null => 0, >= -50 => 3, >= -70 => 2, _ => 1 };
            for (int i = 0; i < signalBars.Children.Count; i++)
                signalBars.Children[i].Opacity = i < strength ? 1 : .22;
            string hint = dbm.HasValue ? $"{dbm} dBm" : T("信号不可用");
            ToolTipService.SetToolTip(signalBars, hint);
            AutomationProperties.SetName(signalBars, F("蓝牙信号 {0}", hint));
        }
        if (micText is not null)
            micText.Text = Activity(status?.Microphone);
        if (speakerText is not null)
            speakerText.Text = Activity(status?.Speaker);
    }

    private static string Activity(bool? active) => T(active switch { true => "正在传输", false => "空闲", null => "—" });

    private void UpdateActions()
    {
        DongleSession? bridge = session?.Dongle;
        ActionBar.Visibility = bridge is not null && page is ("audio" or "performance" or "shortcuts")
            ? Visibility.Visible : Visibility.Collapsed;
        PageBody.IsEnabled = !busy;
        GameActions.IsEnabled = !busy;
        HomeSearch.IsEnabled = !busy;
        DeviceDisconnect.IsEnabled = !busy;
        bool showProgress = busy && ActionBar.Visibility == Visibility.Visible;
        OperationLoading.Visibility = VisibilityFor(showProgress);
        if (OperationLoading.Content is DotLoadingIndicator loading)
            loading.IsActive = showProgress;
        bool showPageProgress = busy && session is not null && !showProgress;
        PageOperationStatus.Visibility = VisibilityFor(showPageProgress);
        pageOperationLoading.IsActive = showPageProgress;
        pageOperationText.Text = showPageProgress ? T(busyText) : "";
        bool canUse = bridge is not null && !busy;
        ApplyButton.IsEnabled = canUse && bridge!.HasDraft;
        SaveButton.IsEnabled = canUse;
        ReloadButton.IsEnabled = canUse;
        EditState.Text = T(busy ? busyText : bridge switch
        {
            { HasDraft: true } => "有未应用的更改",
            { NeedsSave: true } => "已应用 · 待写入闪存",
            { NeedsReconnect: true } => "需要重连 USB",
            _ => "与设备设置一致"
        });
    }

    private void Notify(string title, string message, InfoBarSeverity severity)
    {
        if (session is null && !showSettingsStandalone)
        {
            gateNotice = (title, message, severity);
            return;
        }
        Notice.Title = T(title);
        Notice.Message = T(message);
        Notice.Severity = severity;
        Notice.IsOpen = true;
    }

    private async Task<bool> ConfirmAsync(string title, string message, string primary, bool destructive = false)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
            Title = T(title),
            Content = Secondary(message),
            PrimaryButtonText = T(primary),
            CloseButtonText = T("取消"),
            DefaultButton = ContentDialogButton.Close
        };
        dialogOpen = true;
        try { return await ShowGalaxyDialogAsync(dialog, destructive) == ContentDialogResult.Primary; }
        finally { dialogOpen = false; }
    }

    private void Section(string title, string? description = null)
    {
        var heading = new TextBlock { Text = T(title), Style = ResourceStyle("GalaxySubheading") };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        featureAnchors.TryAdd(title, heading);
        PageContent.Children.Add(heading);
        if (description is not null)
            PageContent.Children.Add(Secondary(description));
    }

    private Border Card(string title, string? description, string glyph, FrameworkElement control, string? help = null,
        Action? openHelp = null, FrameworkElement? icon = null)
    {
        var grid = new Grid { ColumnSpacing = 11, MinHeight = 36 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Border
        {
            Style = ResourceStyle("GalaxyRowIcon"),
            Child = icon ?? CreateCardIcon(glyph)
        });

        var labels = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var heading = new TextBlock { Text = T(title), VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        if (string.IsNullOrWhiteSpace(help) || (description is not null && T(help).Trim() == T(description).Trim()))
            labels.Children.Add(heading);
        else
        {
            var labelRow = new Grid { ColumnSpacing = 7, HorizontalAlignment = HorizontalAlignment.Left };
            labelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            labelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            labelRow.Children.Add(heading);
            var question = Button("?", async (_, _) =>
            {
                if (openHelp is not null)
                    openHelp();
                else
                    await ShowHelpAsync(title, help);
            });
            question.Width = question.Height = 28;
            question.MinHeight = 28;
            question.Padding = new Thickness(0);
            string hint = F("查看 {0} 的说明", T(title));
            ToolTipService.SetToolTip(question, hint);
            AutomationProperties.SetName(question, hint);
            Grid.SetColumn(question, 1);
            labelRow.Children.Add(question);
            labels.Children.Add(labelRow);
        }
        if (!string.IsNullOrEmpty(description))
            labels.Children.Add(Secondary(description));
        Grid.SetColumn(labels, 1);
        grid.Children.Add(labels);
        Grid.SetColumn(control, 2);
        control.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(control);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        HorizontalAlignment alignment = control.HorizontalAlignment;
        grid.SizeChanged += (_, args) =>
        {
            bool narrow = args.NewSize.Width < 400;
            Grid.SetRow(control, narrow ? 1 : 0);
            Grid.SetColumn(control, narrow ? 1 : 2);
            Grid.SetColumnSpan(control, narrow ? 2 : 1);
            control.HorizontalAlignment = narrow ? HorizontalAlignment.Left : alignment;
            grid.RowSpacing = narrow ? 8 : 0;
        };

        var row = new Border { Style = ResourceStyle("SettingsCard"), Child = grid, Tag = SettingRow };
        featureAnchors.TryAdd(title, row);
        return row;
    }

    private async Task ShowHelpAsync(string title, string content)
    {
        if (dialogOpen)
            return;
        var help = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = T(title),
            Content = Secondary(content),
            CloseButtonText = T("关闭"), DefaultButton = ContentDialogButton.Close
        };
        dialogOpen = true;
        try { await ShowGalaxyDialogAsync(help); }
        finally { dialogOpen = false; }
    }

    private static TextBlock Secondary(string text) => new() { Text = T(text), Style = ResourceStyle("SecondaryText") };

    private static void SetAvailability(UIElement element, bool available, string hint)
    {
        element.Opacity = available ? 1 : .5;
        ToolTipService.SetToolTip(element, available ? null : T(hint));
        if (element is GalaxyNavButton item)
        {
            item.IsEnabled = available;
            item.IsTabStop = available;
            AutomationProperties.SetHelpText(item, available ? "" : T(hint));
        }
    }

    private static FrameworkElement SliderReadout(Slider slider, string format = "{0:0}")
    {
        var value = Readout(F(format, slider.Value));
        value.MinWidth = 53;
        value.IsTextSelectionEnabled = false;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(slider);
        row.Children.Add(value);
        slider.ValueChanged += (_, args) => value.Text = F(format, args.NewValue);
        return row;
    }

    private static Style ResourceStyle(string resource) => (Style)Application.Current.Resources[resource];

    private static DataTemplate IconDrawing(string resource) => (DataTemplate)Application.Current.Resources[resource];

    private static FrameworkElement CreateCardIcon(string glyph)
    {
        string? drawing = glyph switch
        {
            "\uE702" => "IconBluetooth",
            "\uE713" => "IconSettings",
            "\uE72C" => "IconRefresh",
            "\uE765" => "IconKeyboard",
            "\uE767" => "IconSpeaker",
            "\uE774" => "IconGlobe",
            "\uE781" => "IconLight",
            "\uE7E7" => "IconBell",
            "\uE7FC" => "IconController",
            "\uE83E" => "IconCharging",
            "\uE850" => "IconBattery",
            "\uE88E" => "IconUsb",
            "\uE8AB" or "\uE8BB" => "IconRemap",
            "\uE8B7" => "IconDevices",
            "\uE945" => "IconPower",
            "\uE962" => "IconTouchpad",
            "\uE968" => "IconLink",
            "\uE9D9" => "IconDiagnostics",
            "\uEC4F" => "IconMusic",
            _ => null
        };
        return drawing is not null
            ? new RoundedIcon { Drawing = IconDrawing(drawing), Style = ResourceStyle("GalaxyRowDrawing") }
            : new FontIcon { Glyph = glyph, Style = ResourceStyle("GalaxyRowGlyph") };
    }

    private static TextBlock Readout(string text) => new()
    {
        Text = T(text), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
        MaxWidth = 180, TextAlignment = TextAlignment.Right, IsTextSelectionEnabled = true
    };

    private static Button Button(string text, RoutedEventHandler onClick, bool accent = false)
    {
        var button = new Button { Content = T(text) };
        if (accent)
            button.Style = ResourceStyle("GalaxyPrimary");
        button.Click += onClick;
        padActions.Add(button, onClick);
        return button;
    }

    private static SettingChoice[] Indexed(IEnumerable<string> options) =>
        options.Select((text, i) => new SettingChoice(i, text)).ToArray();

    private static ComboBox Choice(string label, IEnumerable<SettingChoice> items, int value)
    {
        var options = items.ToList();
        if (options.All(option => option.Value != value))
            options.Add(new SettingChoice(value, $"HID 0x{value:X2}"));
        var box = new ComboBox { ItemsSource = options, MinWidth = 136, MaxWidth = 185, MinHeight = 36,
            CornerRadius = new CornerRadius(8),
            SelectedIndex = options.FindIndex(option => option.Value == value) };
        AutomationProperties.SetName(box, T(label));
        return box;
    }
}
