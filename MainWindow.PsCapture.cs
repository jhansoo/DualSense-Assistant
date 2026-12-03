using Microsoft.UI.Xaml.Controls;
using Key = DS5Dongle.Settings.KeyboardShortcut.Key;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private PsCaptureGesture? psCapture;
    private Task<bool>? psCaptureWork;

    private void RenderPsCaptureSettings()
    {
        Section("截屏与录屏");
        AppToggle("启用 PS 键捕获", "短按后松开截屏，长按约 0.6 秒开始或停止录屏。开启时，捕获优先于其他应用内 PS 键功能。",
            "\uE722", preferences.PsCaptureEnabled, value =>
            {
                preferences.PsCaptureEnabled = value;
                RefreshPsCapture();
                RefreshGameBarMapping();
                lastGameBarButtons = null;
                SyncInputMonitor();
            });

        var provider = Choice("捕获工具", Indexed(["Xbox Game Bar", "NVIDIA Overlay"]), (int)preferences.PsCaptureProvider);
        provider.SelectionChanged += (_, _) =>
        {
            if (provider.SelectedIndex < 0)
                return;
            preferences.PsCaptureProvider = (CaptureProvider)provider.SelectedIndex;
            RefreshPsCapture();
            SavePreferences();
        };
        PageContent.Children.Add(Card("捕获工具", "请先启用所选工具，并保留默认捕获快捷键。", "\uE713", provider));
    }

    private void RefreshPsCapture() => Volatile.Write(ref psCapture,
        preferences.PsCaptureEnabled ? new PsCaptureGesture(preferences.PsCaptureProvider) : null);

    private async void RunPsCapture(ControllerInputMonitor monitor, PsCaptureGesture capture, CaptureAction action, long capturedAt)
    {
        if (inputMonitor != monitor || psCapture != capture || monitor.Completion.IsCompleted || psCaptureWork is not null ||
            windowClosed || waitingToClose ||
            (windowActive && IsControllerInputReading) || Environment.TickCount64 - capturedAt > 1500)
            return;

        bool screenshot = action == CaptureAction.Screenshot;
        psCaptureWork = capture.Provider == CaptureProvider.Nvidia
            ? KeyboardShortcut.SendCaptureAsync(Key.LeftAlt, screenshot ? Key.F1 : Key.F9)
            : KeyboardShortcut.SendCaptureAsync(Key.LeftWindows, Key.LeftAlt, screenshot ? Key.PrintScreen : Key.R);
        bool sent;
        try { sent = await psCaptureWork; }
        finally { psCaptureWork = null; }
        if (!sent && !windowClosed && !waitingToClose)
            Notify("无法发送捕获快捷键", "如果游戏以管理员身份运行，Windows 可能会阻止来自本应用的快捷键。", InfoBarSeverity.Warning);
    }
}
