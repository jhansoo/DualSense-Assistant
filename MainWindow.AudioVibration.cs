using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private CancellationTokenSource? audioVibrationCancellation;
    private Task? audioVibrationWork;
    private string? audioVibrationError;
    private TextBlock? audioVibrationState;
    private bool? audioVibrationHd;

    private void RenderAudioVibration()
    {
        bool available = session?.HasOutput == true;
        AppToggle("启用体感音乐", "从 Windows 默认播放设备获取声音。有可用的手柄四声道输出时使用立体声触觉，否则使用普通震动。", "\uE767",
            preferences.AudioVibrationEnabled, enabled =>
            {
                preferences.AudioVibrationEnabled = enabled;
                audioVibrationError = null;
                if (enabled)
                    StartAudioVibration();
                else
                    audioVibrationCancellation?.Cancel();
                UpdateAudioVibrationState();
            }, available, "此设备没有兼容的手柄输出接口。");
        var strength = PreviewSlider("体感音乐强度", 1, 100, preferences.AudioVibrationStrength);
        strength.IsEnabled = available;
        strength.ValueChanged += (_, args) =>
        {
            preferences.AudioVibrationStrength = (int)args.NewValue;
            SavePreferences();
        };
        PageContent.Children.Add(Card("体感音乐强度", null, "\uE9D9", SliderReadout(strength, "{0:0}%")));
        audioVibrationState = Readout("");
        PageContent.Children.Add(Card("体感音乐状态", "停止播放时会自动停止震动。音频只在本机处理。", "\uE946", audioVibrationState));
        UpdateAudioVibrationState();
    }

    private async void StartAudioVibration()
    {
        if (!preferences.AudioVibrationEnabled || audioVibrationWork is not null || windowClosed || waitingToClose ||
            session is not { HasOutput: true } current)
            return;
        using var cancellation = new CancellationTokenSource();
        audioVibrationCancellation = cancellation;
        audioVibrationError = null;
        audioVibrationHd = null;
        audioVibrationWork = Task.Run(() => AudioVibration.RunAsync(current, () => preferences.AudioVibrationStrength, hd =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (audioVibrationCancellation == cancellation && !cancellation.IsCancellationRequested)
                {
                    audioVibrationHd = hd;
                    UpdateAudioVibrationState();
                }
            });
        }, cancellation.Token));
        UpdateAudioVibrationState();
        try { await audioVibrationWork; }
        catch (Exception error) when (error is IOException or COMException or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            if (!cancellation.IsCancellationRequested && session == current && !windowClosed && !waitingToClose)
            {
                audioVibrationError = error.Message;
                if (page == "audio-vibration")
                    Notify("体感音乐未能启动或已中断", error.Message, InfoBarSeverity.Warning);
            }
        }
        finally
        {
            audioVibrationWork = null;
            audioVibrationCancellation = null;
            audioVibrationHd = null;
            if (!windowClosed && !waitingToClose && (session != current || cancellation.IsCancellationRequested))
                StartAudioVibration();
            UpdateAudioVibrationState();
        }
    }

    private async Task StopAudioVibrationAsync()
    {
        audioVibrationCancellation?.Cancel();
        if (audioVibrationWork is Task pending)
        {
            try { await pending; }
            catch (Exception error) when (error is IOException or COMException or InvalidDataException or InvalidOperationException or TimeoutException) { }
        }
    }

    private void UpdateAudioVibrationState()
    {
        if (page == "audio-vibration" && audioVibrationState is not null)
            audioVibrationState.Text = T(audioVibrationError is not null ? "体感音乐未能启动或已中断"
                : audioVibrationWork is not null && audioVibrationCancellation?.IsCancellationRequested != true
                    ? audioVibrationHd switch { true => "立体声触觉", false => "普通震动", null => "正在监听系统播放音频" }
                    : "未启用");
    }
}
