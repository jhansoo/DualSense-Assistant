using System.ComponentModel;
using System.Globalization;
using System.Security;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private readonly AppPreferences preferences = AppPreferences.Load();
    private readonly DispatcherTimer batteryTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer releaseTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly CancellationTokenSource closing = new();
    private readonly UISettings windowsColors = new();
    private readonly SolidColorBrush accent = new();
    private readonly SolidColorBrush accentSecondary = new();
    private readonly SolidColorBrush accentPressed = new();
    private readonly SolidColorBrush accentText = new();
    private readonly SolidColorBrush accentSelection = new();
    private readonly SolidColorBrush accentSelectionText = new();
    private Task? batteryWork;
    private BatteryNotification? batteryNotification;
    private BatteryReading? battery;
    private uint? sensorTime;
    private long lastFreshReading;
    private bool? wasPowered;
    private bool lowAlertShown;
    private bool waitingToClose;
    private bool readyToClose;
    private bool windowActive;
    private bool checkedOnLaunch;
    private bool checking;
    private UpstreamRelease? latestRelease;
    private string? updateError;
    private TextBlock? releaseText;

    private static string T(string key) => L10n.Text(key);
    private static string F(string key, params object[] args) => L10n.Format(key, args);

    private void InitializeExtras()
    {
        Root.RequestedTheme = (ElementTheme)preferences.Theme;
        ApplyBackdrop();
        SetAccentResources();
        ApplyAccent();
        windowsColors.ColorValuesChanged += OnSystemColorsChanged;
        batteryTimer.Tick += OnBatteryTick;
        lightTimer.Tick += OnLightTick;
        debugTimer.Tick += (_, _) => ReadDiagnosticsFrame();
        Root.ActualThemeChanged += (_, _) => ApplyAccent();
        releaseTimer.Tick += async (_, _) => await CheckUpdatesAsync(manual: false);
        releaseTimer.Start();
        Activated += async (_, args) =>
        {
            windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
            if (!windowActive)
            {
                if (previewUsesTrigger && !preferences.KeepTriggerPlaying)
                    previewCancellation?.Cancel();
                return;
            }
            await OfferUpstreamUpdateAsync();
            if (checkedOnLaunch)
                return;
            checkedOnLaunch = true;
            try
            {
                await Task.Delay(1500, closing.Token);
                await CheckUpdatesAsync(manual: false);
            }
            catch (OperationCanceledException) { }
        };
        AppWindow.Closing += OnWindowClosing;
    }

    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (waitingToClose)
        {
            args.Cancel = !readyToClose;
            return;
        }
        if (preferences.KeepRunningAfterClose && TryHideToTray())
        {
            args.Cancel = true;
            return;
        }
        if (lightWasChanged || lightWork is not null || previewWork is not null || audioVibrationWork is not null)
        {
            args.Cancel = true;
            _ = ExitApplicationAsync();
        }
    }

    private async Task ExitApplicationAsync()
    {
        if (waitingToClose || windowClosed)
            return;
        waitingToClose = true;
        await Task.Yield();
        try
        {
            batteryTimer.Stop();
            lightTimer.Stop();
            StopDiagnostics();
            await StopAudioVibrationAsync();
            await StopPreviewAsync();
            if (lightWork is Task pending)
                await pending;
            await RestoreLightAsync();
        }
        finally
        {
            readyToClose = true;
            Close();
        }
    }

    private void CloseExtras()
    {
        ClearTrayIcon();
        batteryTimer.Stop();
        lightTimer.Stop();
        StopDiagnostics();
        StopInputMonitor();
        StopMouseSimulation();
        audioVibrationCancellation?.Cancel();
        StopVirtualController();
        releaseTimer.Stop();
        closing.Cancel();
        windowsColors.ColorValuesChanged -= OnSystemColorsChanged;
        batteryNotification?.Close();
    }

    private void LocalizeShell()
    {
        Root.Language = L10n.Language;
        Title = AppTitleText.Text = Upstream.AppName;
        DevicePage.Content = "Home";
        HomeSearch.PlaceholderText = T("搜索功能");
        AutomationProperties.SetName(HomeSearch, HomeSearch.PlaceholderText);
        DongleGroup.Text = T("DS5 Dongle 附加功能");
        GameLibraryPage.Content = T("游戏库");
        AudioPage.Content = T("反馈与音频");
        PowerPage.Content = T("性能与电源");
        RemapPage.Content = T("按键映射");
        ShortcutsPage.Content = T("快捷键");
        ExtrasPage.Content = T("电池");
        LightingPage.Content = T("光条");
        DiagnosticsPage.Content = T("调试");
        MousePage.Content = T("触摸板");
        CompatibilityPage.Content = T("兼容性");
        AudioVibrationPage.Content = T("体感音乐");
        SettingsPage.Content = T("设置");
        ApplyLabel.Text = T("应用");
        SaveLabel.Text = T("写入闪存");
        ReloadLabel.Text = T("重新读取");
        AutomationProperties.SetName(ApplyButton, ApplyLabel.Text);
        AutomationProperties.SetName(SaveButton, SaveLabel.Text);
        AutomationProperties.SetName(ReloadButton, ReloadLabel.Text);
        ToolTipService.SetToolTip(ApplyButton, ApplyLabel.Text);
        ToolTipService.SetToolTip(SaveButton, SaveLabel.Text);
        ToolTipService.SetToolTip(ReloadButton, ReloadLabel.Text);
        RefreshSidebarNames();
        UpdateBatteryLabel();
        UpdateConnectionLabel();
    }

    private void RenderAppSettings()
    {
        Section("语言与外观");
        var language = Choice("语言/Language", Indexed(L10n.LanguageNames), L10n.Index);
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedIndex < 0 || language.SelectedIndex == L10n.Index)
                return;
            preferences.Language = L10n.Codes[language.SelectedIndex];
            L10n.Select(preferences.Language);
            Notice.IsOpen = false;
            batteryNotification?.HidePopup();
            LocalizeShell();
            RenderPage();
            SavePreferences();
        };
        PageContent.Children.Add(Card("语言/Language", null, "\uE8C1", language));

        var theme = Choice("应用外观", Indexed(["跟随 Windows", "浅色", "深色"]), preferences.Theme);
        theme.SelectionChanged += (_, _) =>
        {
            if (theme.SelectedIndex < 0)
                return;
            preferences.Theme = theme.SelectedIndex;
            Root.RequestedTheme = (ElementTheme)preferences.Theme;
            SavePreferences();
        };
        PageContent.Children.Add(Card("应用外观", null, "\uE790", theme));

        var colorPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        colorPanel.Children.Add(new Border { Background = accent, Width = 24, Height = 24, CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center });
        colorPanel.Children.Add(Button("选择颜色…", async (_, _) => await ChooseAccentAsync()));
        PageContent.Children.Add(Card("界面强调色", "应用到侧边栏选中标记、开关和主要控件。", "\uE790", colorPanel));

        AppToggle("透明磨砂玻璃", "使用 Windows Acrylic 显示模糊的桌面背景。", "\uE91B", preferences.Acrylic, value =>
        {
            preferences.Acrylic = value;
            ApplyBackdrop();
        });

        AppToggle("关闭窗口后继续运行 DualSense Assistant", "关闭窗口时隐藏到系统托盘。你可以从托盘打开窗口或退出程序。", "\uE7F4",
            preferences.KeepRunningAfterClose, value => preferences.KeepRunningAfterClose = value);

        Section("DS5 Dongle");
        bool available = session?.Dongle is not null;
        var restore = Button("恢复默认值…", async (_, _) =>
        {
            if (session?.Dongle is not DongleSession current ||
                !await ConfirmAsync("恢复默认设置？", "会将设备配置恢复为默认值并放入草稿。你可以检查后再应用或写入闪存。", "恢复默认值"))
                return;
            current.StageConfigDefaults();
            Notify("已恢复默认值到草稿", "请在 DS5 Dongle 附加功能页应用或写入闪存。", InfoBarSeverity.Informational);
            UpdateActions();
        });
        restore.IsEnabled = available;
        var resetCard = Card("恢复配置默认值", "按键映射和快捷键可以在各自页面重置。", "\uE777", restore);
        SetAvailability(resetCard, available, DongleOnly);
        PageContent.Children.Add(resetCard);

        AppToggle("自动检查更新", "发现新的 DS5Dongle 正式版时，在软件内显示更新提示。", "\uE72C",
            preferences.AutoUpdate, value =>
            {
                preferences.AutoUpdate = value;
                if (value)
                    _ = CheckUpdatesAsync(manual: false);
            });
        releaseText = Secondary(ReleaseStatus());
        var checkPanel = new StackPanel { Spacing = 8 };
        checkPanel.Children.Add(releaseText);
        checkPanel.Children.Add(Button("检查更新", async (_, _) => await CheckUpdatesAsync(manual: true)));
        PageContent.Children.Add(Card("DS5 Dongle 更新", F("适配器固件基准 v{0}", Upstream.Baseline), "\uE896", checkPanel));

        RenderAbout();
    }

    private void RenderBatterySettings()
    {
        Section("电池提醒");
        AppToggle("低电量弹窗", "低于或达到阈值时，在屏幕右上方显示 5 秒。", "\uE850", preferences.Battery.LowPopup,
            value => preferences.Battery = preferences.Battery with { LowPopup = value });
        var threshold = new Slider { Minimum = 1, Maximum = 100, Value = preferences.Battery.Threshold, Width = 136 };
        AutomationProperties.SetName(threshold, T("低电量阈值（%）"));
        threshold.ValueChanged += (_, args) =>
        {
            int value = (int)Math.Clamp(Math.Round(args.NewValue), 1, 100);
            if (preferences.Battery.Threshold != value)
            {
                preferences.Battery = preferences.Battery with { Threshold = value };
                SavePreferences();
            }
        };
        PageContent.Children.Add(Card("低电量阈值（%）", "同时用于低电量弹窗和红色光条。", "\uE9D9", SliderReadout(threshold, "{0:0}%")));
        AppToggle("充电弹窗", "连接或断开交流电时，在屏幕右上方显示 5 秒。", "\uE83E", preferences.Battery.ChargingPopup,
            value => preferences.Battery = preferences.Battery with { ChargingPopup = value });
        AppToggle("断开连接弹窗", "手柄断开连接时，在屏幕右上方显示 5 秒。", "\uE968", preferences.Battery.DisconnectPopup,
            value => preferences.Battery = preferences.Battery with { DisconnectPopup = value });
        AppToggle("弹窗音效", "弹窗出现时播放 Windows 通知声。", "\uE767", preferences.Battery.Sound,
            value => preferences.Battery = preferences.Battery with { Sound = value });

        Section("低电量闪烁红色");
        bool output = session?.HasOutput == true;
        AppToggle("低电量时闪烁红色", "连接设置会话后生效。结束闪烁时恢复固件默认颜色。游戏也可能控制光条。", "\uE781", preferences.Battery.Blink,
            value =>
            {
                preferences.Battery = preferences.Battery with { Blink = value };
                lightAvailable = true;
                UpdateLightTimer();
            }, output, "此设备没有兼容的手柄输出接口。");
        AppToggle("用玩家指示灯显示电量", "75% 至 100% 亮四个灯，50% 至 74% 亮三个灯，25% 至 49% 亮两个灯，其余亮一个灯。",
            "\uE850", preferences.Battery.PlayerLights, value =>
            {
                preferences.Battery = preferences.Battery with { PlayerLights = value };
                lightAvailable = true;
                UpdateLightTimer();
            }, output, "此设备没有兼容的手柄输出接口。");
    }

    private void AppToggle(string title, string description, string glyph, bool state, Action<bool> changed,
        bool available = true, string hint = "", FrameworkElement? icon = null)
    {
        var toggle = new ToggleSwitch { IsOn = state, OnContent = T("开"), OffContent = T("关"), MinWidth = 0, IsEnabled = available };
        AutomationProperties.SetName(toggle, T(title));
        toggle.Toggled += (_, _) =>
        {
            changed(toggle.IsOn);
            SavePreferences();
        };
        var card = Card(title, description, glyph, toggle, icon: icon);
        SetAvailability(card, available, hint);
        PageContent.Children.Add(card);
    }

    private static HyperlinkButton SourceLink(string text, string url) => new() { Content = T(text), NavigateUri = new Uri(url) };

    private void SavePreferences()
    {
        try { preferences.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Notify("无法保存应用设置", error.Message, InfoBarSeverity.Warning); }
    }

    private async Task ChooseAccentAsync()
    {
        var picker = new ColorPicker { Color = accent.Color, IsAlphaEnabled = false, IsHexInputVisible = true };
        AutomationProperties.SetName(picker, T("界面强调色"));
        var pickerDialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, Title = T("界面强调色"), RequestedTheme = Root.RequestedTheme, Content = picker,
            PrimaryButtonText = T("应用"), SecondaryButtonText = T("使用系统颜色"), CloseButtonText = T("取消")
        };
        dialogOpen = true;
        try
        {
            var result = await ShowGalaxyDialogAsync(pickerDialog);
            if (result == ContentDialogResult.None)
                return;
            Color color = picker.Color;
            preferences.Accent = result == ContentDialogResult.Primary ? $"{color.R:X2}{color.G:X2}{color.B:X2}" : null;
            ApplyAccent();
            SavePreferences();
        }
        finally { dialogOpen = false; }
    }

    private void SetAccentResources()
    {
        var palette = new ResourceDictionary();
        foreach (string theme in new[] { "Light", "Dark" })
        {
            var resources = new ResourceDictionary();
            foreach (string prefix in new[] { "AccentButtonBackground", "SliderTrackValueFill", "SliderThumbBackground", "ToggleSwitchFillOn", "ToggleSwitchStrokeOn" })
            {
                resources[prefix] = accent;
                resources[prefix + "PointerOver"] = accentSecondary;
                resources[prefix + "Pressed"] = accentPressed;
            }
            foreach (string prefix in new[] { "AccentButtonForeground", "ToggleSwitchKnobFillOn" })
                foreach (string suffix in new[] { "", "PointerOver", "Pressed" })
                    resources[prefix + suffix] = accentText;
            resources["GalaxyActionBrush"] = accentSelection;
            resources["GalaxyActionTextBrush"] = accentSelectionText;
            resources["GalaxySelectionBrush"] = accentSelection;
            resources["GalaxySelectionTextBrush"] = accentSelectionText;
            palette.ThemeDictionaries[theme] = resources;
        }
        Root.Resources.MergedDictionaries.Add(palette);
    }

    private void OnSystemColorsChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!windowClosed && preferences.Accent is null)
            ApplyAccent();
    });

    private void ApplyAccent()
    {
        Color value = windowsColors.GetColorValue(UIColorType.Accent);
        if (preferences.Accent is { Length: 6 } hex && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            value = ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        double Luminance(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        bool light = 0.2126 * Luminance(value.R) + 0.7152 * Luminance(value.G) + 0.0722 * Luminance(value.B) > 0.179;
        accentText.Color = light ? Colors.Black : Colors.White;
        Color edge = light ? Colors.White : Colors.Black;
        accent.Color = value;
        accentSecondary.Color = Blend(value, edge, 0.1);
        accentPressed.Color = Blend(value, edge, 0.2);
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        accentSelection.Color = Blend(value, dark ? ColorHelper.FromArgb(255, 36, 39, 45) : Colors.White, dark ? 0.74 : 0.84);
        accentSelectionText.Color = Blend(value, dark ? Colors.White : Colors.Black, 0.65);
    }

    private static Color Blend(Color color, Color other, double ratio) => ColorHelper.FromArgb(255,
        (byte)(color.R + (other.R - color.R) * ratio), (byte)(color.G + (other.G - color.G) * ratio), (byte)(color.B + (other.B - color.B) * ratio));

    private void OpenWebConfiguration()
    {
        try
        {
            if (Upstream.OpenChromium())
                return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException) { }
        Notify("无法打开网页配置", "没有找到可启动的 Chromium 浏览器。请安装 Chrome、Edge、Brave 或其他受支持的浏览器。", InfoBarSeverity.Warning);
    }

    private async Task CheckUpdatesAsync(bool manual)
    {
        if (checking || windowClosed || !(manual || preferences.AutoUpdate))
            return;
        checking = true;
        updateError = null;
        UpdateReleaseText();
        try { latestRelease = await Upstream.LatestAsync(closing.Token); }
        catch (OperationCanceledException) when (windowClosed) { }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
        {
            updateError = "暂时无法连接 GitHub 或读取发行版本。";
        }
        finally { checking = false; }
        if (!windowClosed)
        {
            UpdateReleaseText();
            await OfferUpstreamUpdateAsync(manual);
        }
    }

    private Version InstalledBaseline => Upstream.ParseVersion(session?.Dongle?.Version) ?? Upstream.Baseline;

    private string ReleaseStatus() => checking ? T("正在检查…") : updateError is not null ? T(updateError)
        : latestRelease is null ? T("尚未检查") : latestRelease.Version > InstalledBaseline ? F("发现上游版本 {0}", latestRelease.Tag)
        : F("已经是最新正式版（{0}）", latestRelease.Tag);

    private void UpdateReleaseText()
    {
        if (page == "app" && releaseText is not null)
            releaseText.Text = ReleaseStatus();
    }

    private async Task OfferUpstreamUpdateAsync(bool manual = false)
    {
        UpdateReleaseText();
        if (windowClosed || busy || dialogOpen || Root.XamlRoot is null || latestRelease is not UpstreamRelease release ||
            release.Version <= InstalledBaseline || updateError is not null ||
            (!manual && (!preferences.AutoUpdate || !windowActive || release.Tag == preferences.NotifiedRelease)))
            return;
        var popup = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme,
            Title = T("DS5Dongle 更新"), Content = Secondary("DS5Dongle 有更新的版本，可以使用最新的原生 DS5Dongle"),
            PrimaryButtonText = T("查看 GitHub 发布"), CloseButtonText = T("关闭"), DefaultButton = ContentDialogButton.Close
        };
        dialogOpen = true;
        try
        {
            var result = await ShowGalaxyDialogAsync(popup);
            if (windowClosed)
                return;
            preferences.NotifiedRelease = release.Tag;
            SavePreferences();
            if (result == ContentDialogResult.Primary)
                Upstream.OpenUrl(release.Url);
        }
        catch (Win32Exception)
        {
            Notify("无法打开 GitHub", release.Url, InfoBarSeverity.Warning);
        }
        finally { dialogOpen = false; }
    }

    private void StartBatteryMonitoring()
    {
        ResetBatteryMonitoring();
        batteryTimer.Start();
        UpdateLightTimer();
    }

    private void ResetBatteryMonitoring()
    {
        batteryTimer.Stop();
        battery = null;
        sensorTime = null;
        lastFreshReading = 0;
        wasPowered = null;
        lowAlertShown = false;
        ResetLightMonitoring();
        UpdateBatteryLabel();
    }

    private void UpdateBatteryLabel()
    {
        string text = battery is BatteryReading reading ? F("电量 {0}%", reading.Percent) : T("电量 —");
        string status = battery is { Charging: true } ? F("{0} · 正在充电", text) : text;
        DeviceBatteryLabel.Text = status;
        DeviceBatteryGauge.Value = battery?.Percent ?? 0;
        DeviceBatteryIcon.Glyph = battery is { Powered: true } ? "\uE83E" : "\uE850";
        SidebarBatteryText.Content = text;
        bool compact = railCompact;
        SidebarBatteryIcon.FontFamily = new FontFamily(compact ? "Segoe UI Variable Text" : "Segoe Fluent Icons");
        SidebarBatteryIcon.FontSize = compact ? 9 : 16;
        SidebarBatteryIcon.Glyph = compact ? (battery is BatteryReading level ? $"{level.Percent}%" : "—")
            : battery is { Powered: true } ? "\uE83E" : "\uE850";
        ToolTipService.SetToolTip(SidebarBattery, status);
        AutomationProperties.SetName(SidebarBattery, status);
    }

    private async void OnBatteryTick(object? sender, object args)
    {
        if (busy || dialogOpen || windowClosed || waitingToClose || batteryWork is not null ||
            lightWork is not null || session is not ControllerSession current)
            return;
        batteryWork = ObserveBatteryAsync(current);
        try { await batteryWork; }
        finally { batteryWork = null; }
    }

    private async Task ObserveBatteryAsync(ControllerSession current)
    {
        BatteryReading? reading = null;
        try { reading = await Task.Run(() => BatteryReading.Read(current.Device)); }
        catch (HidException error) when (error.DeviceRemoved && session == current && !busy && !windowClosed)
        {
            MarkOffline();
            RenderPage();
            return;
        }
        catch (Exception error) when (error is IOException or TimeoutException) { }
        if (busy || dialogOpen || windowClosed || waitingToClose || session != current)
            return;

        long now = Environment.TickCount64;
        if (reading is BatteryReading sample && sample.SensorTime != sensorTime)
        {
            sensorTime = sample.SensorTime;
            lastFreshReading = now;
            battery = sample;
        }
        else if (now - lastFreshReading > 3500)
        {
            if (current.Dongle is not null && sensorTime.HasValue)
            {
                MarkOffline();
                RenderPage();
                return;
            }
            battery = null;
            wasPowered = null;
            lowAlertShown = false;
        }
        UpdateBatteryLabel();

        BatteryOptions options = preferences.Battery;
        bool low = battery is BatteryReading power && !power.Powered && power.Percent <= options.Threshold;
        if (battery is BatteryReading found)
        {
            if (options.ChargingPopup && wasPowered != found.Powered && (wasPowered.HasValue || found.Powered))
                ShowBatteryPopup(current, found.Percent, found.Powered ? BatteryEvent.ChargerConnected : BatteryEvent.ChargerDisconnected);
            wasPowered = found.Powered;
            if (options.LowPopup && low && !lowAlertShown)
            {
                ShowBatteryPopup(current, found.Percent, BatteryEvent.Low);
                lowAlertShown = true;
            }
            if (!low || !options.LowPopup)
                lowAlertShown = false;
        }

    }

    private void ShowBatteryPopup(ControllerSession current, int? percent, BatteryEvent kind)
    {
        batteryNotification ??= new BatteryNotification();
        batteryNotification.ShowPopup(kind, current.Device.Model, percent, preferences.Battery.Sound);
    }

}
