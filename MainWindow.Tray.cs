using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private TrayIcon? trayIcon;

    private bool EnsureTrayIcon()
    {
        if (trayIcon is not null)
            return true;

        var icon = new TrayIcon(WinRT.Interop.WindowNative.GetWindowHandle(this), T(Upstream.AppName),
            T("打开窗口"), T("退出 DualSense Assistant"));
        icon.OpenRequested += () => DispatcherQueue.TryEnqueue(RestoreFromTray);
        icon.ExitRequested += () => DispatcherQueue.TryEnqueue(() => _ = ExitApplicationAsync());
        trayIcon = icon;
        if (!icon.TryShow())
        {
            ClearTrayIcon();
            return false;
        }
        return true;
    }

    private void SetTrayResidence(bool enabled)
    {
        preferences.KeepRunningAfterClose = enabled;
        if (!enabled)
            ClearTrayIcon();
        else if (!EnsureTrayIcon())
            Notify("托盘驻留", T("无法显示托盘图标，关闭窗口时将再次尝试。"), Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning);
    }

    private bool TryHideToTray()
    {
        if (!EnsureTrayIcon())
            return false;
        try { AppWindow.Hide(); }
        catch (COMException)
        {
            ClearTrayIcon();
            return false;
        }
        if (AppWindow.IsVisible)
        {
            ClearTrayIcon();
            return false;
        }

        windowActive = false;
        ResetPadInput();
        SyncInputMonitor();
        previewCancellation?.Cancel();
        trayIcon!.Notify(T("DualSense Assistant 仍在运行"), T("点击系统托盘图标可重新打开窗口。"));
        return true;
    }

    private void RestoreFromTray()
    {
        if (windowClosed || waitingToClose || trayIcon is null)
            return;
        try { AppWindow.Show(); }
        catch (COMException) { return; }
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
    }

    private void ClearTrayIcon()
    {
        trayIcon?.Dispose();
        trayIcon = null;
    }
}
