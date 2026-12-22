using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private VirtualControllerBridge? virtualController;
    private Task? virtualRumbleWork;
    private TextBlock? virtualState;
    private string? virtualError;
    private int? lastGameBarButtons;
    private bool windowsOpensGameBarFromGuide;
    private bool WantsVirtualInput => virtualController is not null || preferences.GameBarEnabled;

    private void RenderCompatibility()
    {
        var mode = Choice("模拟模式", Indexed(["关闭", "Xbox 360", "DualShock 4"]),
            preferences.DualShockEnabled ? 2 : preferences.XboxEnabled ? 1 : 0);
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0)
                return;
            preferences.XboxEnabled = mode.SelectedIndex == 1;
            preferences.DualShockEnabled = mode.SelectedIndex == 2;
            StopVirtualController();
            StartVirtualController();
            SyncInputMonitor();
            SavePreferences();
        };
        PageContent.Children.Add(Card("模拟模式", "选择 Xbox 360 或 DualShock 4。每次只启用一种虚拟手柄。", "\uE7FC", mode));
        virtualState = Readout("");
        UpdateVirtualState();
        var driver = new StackPanel { Spacing = 5 };
        driver.Children.Add(virtualState);
        driver.Children.Add(SourceLink("下载 ViGEmBus", VirtualControllerBridge.DriverUrl));
        PageContent.Children.Add(Card("虚拟控制器状态", "需要单独安装 ViGEmBus。游戏可能同时识别实体手柄和虚拟手柄。", "\uE946", driver));

        AppToggle("转发虚拟手柄震动", "将 Xbox 360 或 DualShock 4 的游戏震动转发到 DualSense。", "\uE7FC", preferences.XboxVibration,
            value => preferences.XboxVibration = value, session?.HasOutput == true, "此设备没有兼容的手柄输出接口。");
        AppToggle("启用 Nintendo Switch 布局", "启用 Nintendo Switch 布局以交换在模拟 Xbox 360 手把下的 X 和 Y 与 A 和 B 按键位置。", "\uE8AB", preferences.SwapXboxFaceButtons, value =>
        {
            preferences.SwapXboxFaceButtons = value;
            if (virtualController is not null)
                virtualController.SwapFaceButtons = value;
        });
        AppToggle("PS 键打开 Xbox Game Bar", "把 PS 键用作 Xbox 键来打开 Xbox Game Bar，可独立于 Xbox 控制器模拟使用。", "",
            preferences.GameBarEnabled, value =>
            {
                preferences.GameBarEnabled = value;
                RefreshGameBarMapping();
                lastGameBarButtons = null;
                SyncInputMonitor();
            }, icon: new Image { Width = 24, Height = 18, VerticalAlignment = VerticalAlignment.Center,
                Source = new SvgImageSource(new Uri("ms-appx:///Assets/PlayStation.svg")) });
        RenderPsCaptureSettings();
    }

    private void StartVirtualController()
    {
        if ((!preferences.XboxEnabled && !preferences.DualShockEnabled) || virtualController is not null || session is not ControllerSession current)
            return;
        virtualError = null;
        try
        {
            Volatile.Write(ref virtualController, new VirtualControllerBridge(current, preferences.DualShockEnabled) { SwapFaceButtons = preferences.SwapXboxFaceButtons });
            RefreshGameBarMapping();
        }
        catch (Exception error) when (VirtualControllerBridge.IsDriverError(error))
        {
            virtualError = "无法启动虚拟控制器。请确认已安装 ViGEmBus，再选择关闭并重试。";
        }
        UpdateVirtualState();
    }

    private void StopVirtualController()
    {
        Interlocked.Exchange(ref virtualController, null)?.Dispose();
        virtualError = null;
        lastGameBarButtons = null;
        UpdateVirtualState();
    }

    private void UpdateVirtualState()
    {
        if (page != "compatibility" || virtualState is null)
            return;
        virtualState.Text = T(virtualError ?? (virtualController?.IsDualShock == true ? "DualShock 4 控制器已连接" : virtualController is not null ? "Xbox 360 控制器已连接" : "模拟模式未启用"));
    }

    private void OnControllerFrame(ControllerInputMonitor monitor, ControllerFrame frame)
    {
        var capture = Volatile.Read(ref psCapture);
        if (Volatile.Read(ref inputMonitor) != monitor)
            return;

        bool reading = Volatile.Read(ref windowActive) && IsControllerInputReading;
        if (capture is not null)
        {
            if (reading)
                capture.Reset();
            else if (capture.Read(frame) is CaptureAction action)
            {
                RunPsCapture(monitor, capture, action, frame.ReceivedAt);
            }

            // Keep the physical PS press out of both virtual controller modes.
            if ((frame.Buttons & Shortcut.PsMask) != 0)
                frame = frame with { Buttons = frame.Buttons & ~Shortcut.PsMask };
        }
        Volatile.Read(ref virtualController)?.Submit(reading ? null : frame);
    }

    private async void PollVirtualRumble(bool hasInput)
    {
        if (virtualController is not VirtualControllerBridge current || virtualRumbleWork is not null)
            return;
        if (current.Failure is string error)
        {
            StopVirtualController();
            virtualError = "虚拟控制器已断开。";
            UpdateVirtualState();
            Notify("虚拟控制器已断开。", error, InfoBarSeverity.Warning);
            SyncInputMonitor();
            return;
        }
        if (!hasInput)
            current.Submit(null);
        if (previewWork is not null || windowClosed || waitingToClose || busy)
            return;
        bool enabled = hasInput && preferences.XboxVibration;
        if (!current.HasRumbleChange(enabled) || session?.HasOutput != true)
            return;
        virtualRumbleWork = Task.Run(() => current.SyncRumble(enabled));
        try { await virtualRumbleWork; }
        catch (Exception failure) when (failure is IOException or InvalidDataException or TimeoutException)
        {
            if (!windowClosed && virtualController == current)
            {
                preferences.XboxVibration = false;
                SavePreferences();
                Notify("虚拟手柄震动转发失败", failure.Message, InfoBarSeverity.Warning);
            }
        }
        finally { virtualRumbleWork = null; }
    }

    private void ReadGameBarInput(ControllerFrame? frame, int presses)
    {
        if (!preferences.GameBarEnabled || preferences.PsCaptureEnabled || frame is null)
        {
            lastGameBarButtons = null;
            return;
        }
        int previous = lastGameBarButtons ?? frame.Buttons;
        lastGameBarButtons = frame.Buttons;
        if ((virtualController is null || virtualController.IsDualShock || !windowsOpensGameBarFromGuide) && ((frame.Buttons | presses) & ~previous & Shortcut.PsMask) != 0)
            OpenGameBar();
    }

    private void RefreshGameBarMapping()
    {
        if (virtualController is not VirtualControllerBridge target)
            return;
        target.MapGuide = preferences.GameBarEnabled && !preferences.PsCaptureEnabled;
        windowsOpensGameBarFromGuide = false;
        try
        {
            windowsOpensGameBarFromGuide = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar",
                "UseNexusForGameBarEnabled", 0) is int value && value != 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    private static void OpenGameBar() => KeyboardShortcut.Send(KeyboardShortcut.Key.LeftWindows, KeyboardShortcut.Key.G);
}
