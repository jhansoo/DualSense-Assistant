using System.ComponentModel;
using System.Security;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private const string AppUpdateTitle = "应用更新";
    private TextBlock? appUpdateText;
    private DotLoadingIndicator? appUpdateLoading;
    private bool checkingAppUpdate;
    private bool manualAppResult, manualDongleResult;

    // Let quick manual checks paint several frames before the result dialog covers the page.
    private static Task UpdateIndicatorInterval(bool manual) => manual ? Task.Delay(550) : Task.CompletedTask;

    private async Task<bool> WaitForUpdateDialogAsync()
    {
        while (!windowClosed && !waitingToClose && (busy || dialogOpen || Root.XamlRoot is null))
        {
            if (!windowActive)
                return false;
            await Task.Delay(120);
        }
        return !windowClosed && !waitingToClose && windowActive;
    }

    private AppRelease? appUpdate;
    private string? appInstallerPath;
    private string? offeredAppUpdate;
    private string appUpdateStatus = "尚未检查";

    private void RenderAppUpdateSettings()
    {
        Section(AppUpdateTitle);
        AppToggle("自动下载应用更新", "自动检查 GitHub 正式版，并在后台下载安装包。安装前会询问你。", "\uE72C",
            preferences.AutoDownloadAppUpdates, enabled =>
            {
                preferences.AutoDownloadAppUpdates = enabled;
                if (enabled)
                    _ = CheckAppUpdateAsync();
            });
        appUpdateText = Secondary(appUpdateStatus);
        appUpdateLoading = CreateLoadingIndicator(16);
        appUpdateLoading.IsActive = checkingAppUpdate;
        var details = new StackPanel { Spacing = 8 };
        details.Children.Add(LoadingStatusRow(appUpdateLoading, appUpdateText));
        details.Children.Add(Button("检查更新", async (_, _) => await CheckAppUpdateAsync(manual: true)));
        PageContent.Children.Add(Card(AppUpdateTitle, F("Windows 版 {0}", Upstream.AppVersion), "\uE896", details));
    }

    private void SetAppUpdateStatus(string message)
    {
        appUpdateStatus = message;
        RefreshAppUpdateStatus();
    }

    private void RefreshAppUpdateStatus()
    {
        if (windowClosed || page != "app")
            return;
        if (appUpdateText is not null)
            appUpdateText.Text = T(appUpdateStatus);
        if (appUpdateLoading is not null)
            appUpdateLoading.IsActive = checkingAppUpdate;
    }

    private async Task CheckAppUpdateAsync(bool manual = false)
    {
        if (manual) manualAppResult = true;
        if (checkingAppUpdate || windowClosed || !(manual || preferences.AutoDownloadAppUpdates))
            return;

        checkingAppUpdate = true;
        var visibleTime = UpdateIndicatorInterval(manual);
        appUpdate = null;
        appInstallerPath = null;
        SetAppUpdateStatus("正在检查…");
        try
        {
            appUpdate = await AppUpdates.LatestAsync(closing.Token);
            if (appUpdate is null)
                appUpdateStatus = "应用已是最新正式版";
            else if (appUpdate.Installer is AppInstallerAsset asset && (manual || preferences.AutoDownloadAppUpdates))
            {
                SetAppUpdateStatus("正在下载安装包…");
                appInstallerPath = await AppUpdates.DownloadAsync(asset, closing.Token);
                appUpdateStatus = "安装包已下载";
            }
            else
                appUpdateStatus = "此版本暂无可验证的兼容安装包";
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or
            JsonException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException or
            OperationCanceledException)
        {
            if (!windowClosed)
                appUpdateStatus = appUpdate is null ? "暂时无法检查应用更新" : "安装包下载或校验失败";
        }
        finally
        {
            await visibleTime;
            checkingAppUpdate = false;
            RefreshAppUpdateStatus();
        }

        await OfferAppUpdateAsync();
    }

    private async Task OfferAppUpdateAsync()
    {
        if (checkingAppUpdate || (!manualAppResult && appUpdate is null))
            return;
        if (!await WaitForUpdateDialogAsync() || checkingAppUpdate)
            return;
        bool manual = manualAppResult;
        var release = appUpdate;
        if (!manual && (!windowActive || !preferences.AutoDownloadAppUpdates || release is null || offeredAppUpdate == release.Tag))
            return;

        manualAppResult = false;
        string? installer = appInstallerPath;
        string? launcher = null;
        if (installer is not null)
        {
            try { launcher = AppUpdates.InstalledLauncher(); }
            catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException) { }
        }

        var content = new StackPanel { Spacing = 12 };
        if (release is not null)
            content.Children.Add(Secondary(F("发现应用版本 {0}", release.Tag)));
        var status = Secondary(appUpdateStatus);
        status.TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap;
        content.Children.Add(status);

        if (launcher is not null)
        {
            var hint = Secondary("请先保存手柄设置。更新期间会显示进度条，完成后会自动重启应用。");
            hint.TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap;
            content.Children.Add(hint);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme,
            Title = T(AppUpdateTitle), Content = content, DefaultButton = ContentDialogButton.Close,
            PrimaryButtonText = T(launcher is not null ? "退出并安装" : installer is not null ? "打开下载文件夹" : ""),
            SecondaryButtonText = release is null ? "" : T("查看 GitHub 发布"),
            CloseButtonText = T("关闭")
        };

        dialogOpen = true;
        try
        {
            if (release is not null)
                offeredAppUpdate = release.Tag;
            ContentDialogResult choice = await ShowGalaxyDialogAsync(dialog);
            if (windowClosed || waitingToClose)
                return;
            if (choice == ContentDialogResult.Secondary && release is not null)
                Upstream.OpenUrl(release.Url);
            if (choice != ContentDialogResult.Primary || installer is null)
                return;
            if (launcher is null)
            {
                Upstream.OpenUrl(Path.GetDirectoryName(installer)!);
                return;
            }
            if (session?.Dongle?.HasDraft == true)
            {
                Notify("还有未应用的更改", T("请先应用手柄设置，再安装应用更新。"), InfoBarSeverity.Warning);
                return;
            }
            AppUpdates.LaunchAfterExit(launcher, installer, release!.Installer!);
            await ExitApplicationAsync();
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Notify(AppUpdateTitle, T("无法打开安装包或发布页面"), InfoBarSeverity.Warning);
            if (session is null && !showSettingsStandalone)
                RenderConnectionGate();
        }
        finally { dialogOpen = false; }
    }
}
