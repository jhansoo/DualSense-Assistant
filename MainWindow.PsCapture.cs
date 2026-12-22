using Microsoft.UI.Xaml.Controls;
using Key = DS5Dongle.Settings.KeyboardShortcut.Key;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private PsCaptureGesture? psCapture;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue captureDispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
    private readonly object captureGate = new();
    private volatile Task<bool>? psCaptureWork;

    private void RenderPsCaptureSettings()
    {
        Section("截屏与录屏");
        AppToggle("启用 PS 键捕获", "短按 PS 键截屏，按住 0.6 至 3 秒后松开可开始或停止录屏。超过 3 秒不触发捕获。开启时，捕获优先于其他应用内 PS 键功能。",
            "\uE722", preferences.PsCaptureEnabled, value =>
            {
                preferences.PsCaptureEnabled = value;
                if (value) StopMouseSimulation();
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
        PageContent.Children.Add(Card("捕获工具", "请先启用所选工具，并保留默认捕获快捷键。游戏与助手的运行权限不一致时，快捷键可能失效。", "\uE713", provider));
    }

    private void RefreshPsCapture() => Volatile.Write(ref psCapture,
        preferences.PsCaptureEnabled ? new PsCaptureGesture(preferences.PsCaptureProvider) : null);

    private async void RunPsCapture(ControllerInputMonitor monitor, PsCaptureGesture capture, CaptureAction action, long capturedAt)
    {
        // Dispatch directly from the monitor. The UI queue may be throttled while a fullscreen game is active.
        Task<bool> work;
        lock (captureGate)
        {
            if (Volatile.Read(ref inputMonitor) != monitor || Volatile.Read(ref psCapture) != capture ||
                psCaptureWork is { IsCompleted: false } || windowClosed || waitingToClose ||
                Environment.TickCount64 - capturedAt > 1500)
                return;
            bool screenshot = action == CaptureAction.Screenshot;
            work = psCaptureWork = capture.Provider == CaptureProvider.Nvidia
                ? KeyboardShortcut.SendCaptureAsync(Key.LeftAlt, screenshot ? Key.F1 : Key.F9)
                : KeyboardShortcut.SendCaptureAsync(Key.LeftWindows, Key.LeftAlt, screenshot ? Key.PrintScreen : Key.R);
        }
        bool sent = await work.ConfigureAwait(false);
        lock (captureGate)
        {
            if (psCaptureWork == work) psCaptureWork = null;
        }
        if (!sent)
            captureDispatcher.TryEnqueue(() =>
            {
                if (windowClosed || waitingToClose || inputMonitor != monitor) return;
                const string title = "无法发送捕获快捷键";
                string detail = T("请松开键盘修饰键，并检查游戏与助手的运行权限是否一致。");
                Notify(title, detail, InfoBarSeverity.Warning);
                if (!windowActive) trayIcon?.Notify(T(title), detail);
            });
    }
}
