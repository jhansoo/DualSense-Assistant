using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private readonly DispatcherTimer lightTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly ForegroundGame foregroundGame = new();
    private readonly Stopwatch animationClock = Stopwatch.StartNew();
    private Task? lightWork;
    private Rgb? lastLightColor;
    private byte? lastPlayerLights;
    private bool lightWasChanged => lastLightColor.HasValue || lastPlayerLights.HasValue;
    private bool lightAvailable = true;

    private void RenderCustomLightbar()
    {
        Section("自定义光条");
        AppToggle("启用自定义光条", "连接手柄后生效。检测到前台游戏时自动暂停，低电量红色提醒优先。", "\uE781",
            preferences.Lightbar.Enabled, value =>
            {
                preferences.Lightbar = preferences.Lightbar with { Enabled = value };
                lightAvailable = true;
                animationClock.Restart();
                UpdateLightTimer();
            });
        var effects = Choice("灯光效果", Indexed(["常亮", "呼吸", "闪烁", "霓虹灯", "关闭灯光"]), (int)preferences.Lightbar.Effect);
        var period = new Slider { Minimum = 0.5, Maximum = 10, StepFrequency = 0.1, LargeChange = 0.5, Width = 136,
            Value = preferences.Lightbar.CycleMilliseconds / 1000.0 };
        AutomationProperties.SetName(period, T("循环周期（秒）"));
        var colorButton = Button("选择颜色…", async (_, _) => await ChooseLightbarColorAsync());
        void UpdateEffectControls()
        {
            var effect = preferences.Lightbar.Effect;
            period.IsEnabled = effect is LightbarEffect.Breathe or LightbarEffect.Blink or LightbarEffect.Neon;
            colorButton.IsEnabled = effect is not (LightbarEffect.Neon or LightbarEffect.Off);
        }
        UpdateEffectControls();
        effects.SelectionChanged += (_, _) =>
        {
            if (effects.SelectedItem is not SettingChoice choice)
                return;
            preferences.Lightbar = preferences.Lightbar with { Effect = (LightbarEffect)choice.Value };
            UpdateEffectControls();
            animationClock.Restart();
            SavePreferences();
        };
        PageContent.Children.Add(Card("灯光效果", null, "\uE7E8", effects));
        var swatch = new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(LightbarDisplayColor()) };
        var colorPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        colorPanel.Children.Add(swatch);
        colorPanel.Children.Add(colorButton);
        PageContent.Children.Add(Card("光条颜色", null, "\uE790", colorPanel));
        period.ValueChanged += (_, args) =>
        {
            int milliseconds = (int)Math.Round(Math.Clamp(args.NewValue, .5, 10) * 10) * 100;
            if (preferences.Lightbar.CycleMilliseconds == milliseconds)
                return;
            preferences.Lightbar = preferences.Lightbar with { CycleMilliseconds = milliseconds };
            animationClock.Restart();
            SavePreferences();
        };
        PageContent.Children.Add(Card("循环周期（秒）", "数值越小，灯光循环越快。", "\uE823", SliderReadout(period, "{0:0.0}")));
    }

    private Windows.UI.Color LightbarDisplayColor()
    {
        Rgb color = Rgb.Parse(preferences.Lightbar.Color);
        return ColorHelper.FromArgb(255, color.Red, color.Green, color.Blue);
    }

    private async Task ChooseLightbarColorAsync()
    {
        var picker = new ColorPicker { Color = LightbarDisplayColor(), IsAlphaEnabled = false, IsHexInputVisible = true };
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = T("光条颜色"), Content = picker,
            PrimaryButtonText = T("应用"), CloseButtonText = T("取消")
        };
        dialogOpen = true;
        try
        {
            if (await ShowGalaxyDialogAsync(dialog) != ContentDialogResult.Primary)
                return;
            var color = picker.Color;
            preferences.Lightbar = preferences.Lightbar with { Color = $"{color.R:X2}{color.G:X2}{color.B:X2}" };
            animationClock.Restart();
            SavePreferences();
            RenderPage();
        }
        finally { dialogOpen = false; }
    }

    private void UpdateLightTimer()
    {
        if (session?.HasOutput == true && (lightWasChanged || lightAvailable &&
            (preferences.Battery.Blink || preferences.Battery.PlayerLights || preferences.Lightbar.Enabled)))
        {
            if (!lightTimer.IsEnabled)
                lightTimer.Start();
        }
        else
            lightTimer.Stop();
    }

    private void ResetLightMonitoring()
    {
        lightTimer.Stop();
        lastLightColor = null;
        lastPlayerLights = null;
        lightAvailable = true;
        animationClock.Restart();
    }

    private async void OnLightTick(object? sender, object args)
    {
        if (busy || dialogOpen || windowClosed || waitingToClose || batteryWork is not null || lightWork is not null ||
            statusRequest is not null || previewWork is not null || session is not ControllerSession current)
            return;
        lightWork = UpdateLightAsync(current);
        try { await lightWork; }
        finally { lightWork = null; }
    }

    private async Task UpdateLightAsync(ControllerSession current)
    {
        bool low = preferences.Battery.Blink && battery is BatteryReading reading && !reading.Powered &&
            reading.Percent <= preferences.Battery.Threshold;
        LightbarOptions custom = preferences.Lightbar;
        if (!lightAvailable)
        {
            await RestoreLightAsync();
            UpdateLightTimer();
            return;
        }

        double elapsed = animationClock.Elapsed.TotalMilliseconds;
        Rgb? desired = null;
        bool game = foregroundGame.IsActive();
        if (low)
            desired = ((long)(elapsed / 650)) % 2 == 0 ? new Rgb(255, 0, 0) : new Rgb();
        else if (custom.Enabled && !game)
        {
            Rgb requested = Rgb.Parse(custom.Color);
            double phase = (elapsed % custom.CycleMilliseconds) / custom.CycleMilliseconds;
            desired = custom.Effect switch
            {
                LightbarEffect.Breathe => requested.AtIntensity(0.08 + 0.92 * ((1 - Math.Cos(2 * Math.PI * phase)) / 2)),
                LightbarEffect.Blink when phase >= .5 => new Rgb(),
                LightbarEffect.Neon => Rgb.Rainbow(phase),
                LightbarEffect.Off => new Rgb(),
                _ => requested
            };
        }
        byte? playerLights = preferences.Battery.PlayerLights && battery is BatteryReading sample ? sample.Percent switch
        {
            >= 75 => (byte)0b11011,
            >= 50 => (byte)0b10101,
            >= 25 => (byte)0b01010,
            _ => (byte)0b00100
        } : null;
        Rgb? color = desired == lastLightColor || (game && !low) ? null : desired ?? current.DefaultLightbar;
        byte? lamps = playerLights == lastPlayerLights ? null : playerLights ?? (byte)0b00100;
        if (color is null && lamps is null)
        {
            lastLightColor = desired;
            UpdateLightTimer();
            return;
        }
        try
        {
            bool verify = !lightWasChanged;
            await Task.Run(() => current.SetLights(color, lamps, verify));
            if (session == current)
            {
                lastLightColor = desired;
                lastPlayerLights = playerLights;
                UpdateLightTimer();
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
        {
            lightAvailable = false;
            if (!windowClosed)
                Notify("无法控制光条", error.Message, InfoBarSeverity.Warning);
            await RestoreLightAsync();
            UpdateLightTimer();
        }
    }

    private async Task RestoreLightAsync()
    {
        if (!lightWasChanged || session is not ControllerSession current)
            return;
        Rgb? color = lastLightColor.HasValue && !foregroundGame.IsActive() ? current.DefaultLightbar : null;
        byte? lamps = lastPlayerLights.HasValue ? (byte)0b00100 : null;
        lastLightColor = null;
        lastPlayerLights = null;
        if (color is null && lamps is null)
            return;
        try { await Task.Run(() => current.SetLights(color, lamps, verify: true)); }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
    }
}
