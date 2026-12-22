using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private readonly DispatcherTimer debugTimer = new() { Interval = TimeSpan.FromMilliseconds(32) };
    private ControllerInputMonitor? inputMonitor;
    private bool shortcutInputReading;
    private bool IsControllerInputReading => page == "debug" || shortcutInputReading;
    private ControllerDebugView? debugView;
    private CancellationTokenSource? previewCancellation;
    private Task? previewWork;
    private bool previewUsesTrigger;
    private bool previewIsAudio, previewNeedsUsb;
    private int failedReadAttempts;
    private Button? playPreviewButton;
    private Button? stopPreviewButton;
    private ContentControl? previewParameters;
    private TextBlock? previewStatus;

    private void RenderDiagnostics()
    {
        ControllerSession? current = session;
        if (current is null)
            PageContent.Children.Add(Card("先连接 DS5Dongle", "连接后即可查看手柄输入并试用震动效果。", "\uE7FC",
                Button("前往设备", (_, _) => SelectPage(DevicePage))));

        Section("实时输入", current?.Dongle is null ? null : "图上显示适配器输出的按键状态。已启用的按键映射会反映在这里。");
        debugView = new ControllerDebugView(current?.Device.Model == "DualSense Edge", accent, current is not null);
        debugView.RetryRequested += () =>
        {
            failedReadAttempts = 0;
            StopInputMonitor();
            StartVirtualController();
            SyncInputMonitor();
        };
        PageContent.Children.Add(debugView);
        if (current is not null)
            SyncInputMonitor();

        Section("震动与自适应扳机", "手柄震动按时长播放。扳机效果持续播放，可手动暂停，切出窗口或离开调试页也会暂停。");
        RenderPreviewControls();
    }

    private void SyncInputMonitor()
    {
        bool navigation = windowActive && preferences.ControllerNavigation;
        if (session is not ControllerSession current || windowClosed || waitingToClose ||
            (!navigation && !IsControllerInputReading &&
                !(preferences.MouseEnabled && current.HasExtendedInput) && !WantsVirtualInput && !preferences.PsCaptureEnabled))
        {
            StopInputMonitor();
            return;
        }
        if (inputMonitor?.Device != current.Device)
        {
            StopInputMonitor();
            var monitor = new ControllerInputMonitor(current.Device);
            Volatile.Write(ref inputMonitor, monitor);
            RefreshPsCapture();
            monitor.FrameReceived += OnControllerFrame;
        }
        debugTimer.Start();
    }

    private void StopInputMonitor()
    {
        debugTimer.Stop();
        ResetPadInput();
        Volatile.Write(ref psCapture, null);
        if (Interlocked.Exchange(ref inputMonitor, null) is ControllerInputMonitor monitor)
        {
            monitor.FrameReceived -= OnControllerFrame;
            monitor.Dispose();
        }
    }

    private void StopDiagnostics()
    {
        previewCancellation?.Cancel();
        debugView = null;
    }

    private void ReadDiagnosticsFrame()
    {
        if (inputMonitor is not ControllerInputMonitor monitor)
            return;
        if (monitor.Completion.IsCompleted)
        {
            debugTimer.Stop();
            StopMouseSimulation();
            if (monitor.Failure is not null && !(windowActive && IsControllerInputReading) && !waitingToClose)
            {
                // Keep the same virtual device connected while the physical HID handle recovers.
                virtualController?.Submit(null);
                PollVirtualRumble(false);
                _ = RecoverInputAsync(monitor);
            }
            else StopVirtualController();
            debugView?.ShowReadError(monitor.Failure);
            return;
        }
        var (frame, presses) = monitor.ReadLatest();
        if (frame is not null) failedReadAttempts = 0;
        debugView?.Update(frame, presses);
        ReadPadNavigation(frame, presses);
        bool reading = windowActive && IsControllerInputReading;
        if (!reading)
        {
            if (preferences.MouseEnabled)
                ReadMouseInput(frame, presses);
            ReadGameBarInput(frame, presses);
        }
        else
            StopMouseSimulation();
        PollVirtualRumble(frame is not null);
    }

    private async Task RecoverInputAsync(ControllerInputMonitor failed)
    {
        // Back off while a game temporarily holds an exclusive handle to the controller.
        int delay = Math.Min(15000, 600 << Math.Min(failedReadAttempts++, 5));
        try { await Task.Delay(delay, closing.Token); }
        catch (OperationCanceledException) { return; }
        if (inputMonitor != failed || session is null || windowClosed || waitingToClose) return;
        StopInputMonitor();
        SyncInputMonitor();
    }

    private void RenderPreviewControls()
    {
        bool supported = session?.HasOutput == true;
        var effectChoices = Indexed(["手柄震动", "扳机阻力", "扳机震动", "扳机段落感", "DualSense 震动"]);
        var kind = Choice("效果模式", effectChoices, 0);
        kind.IsEnabled = supported;
        var side = Choice("扳机选择", Indexed(["双侧 L2 + R2", "左侧 L2", "右侧 R2"]), (int)TriggerSide.Both);
        var left = PreviewSlider("左侧马达（%）", 0, 100, 40);
        var right = PreviewSlider("右侧马达（%）", 0, 100, 25);
        var start = PreviewSlider("扳机起始区段", 0, 9, 3);
        var end = PreviewSlider("扳机结束区段", 1, 8, 6);
        var strength = PreviewSlider("扳机力度", 1, 8, 3);
        var frequency = PreviewSlider("震动频率（Hz）", 1, 120, 20);
        var duration = PreviewSlider("试播时长（秒）", 0.2, 8, 1.0, .2);

        var parameters = new StackPanel { Spacing = 8 };
        var modeRow = Card("效果模式", null, "\uE7FC", kind);
        featureAnchors.TryAdd("DualSense 震动", modeRow);
        parameters.Children.Add(modeRow);
        var demoHint = Secondary("");
        demoHint.TextWrapping = TextWrapping.Wrap;
        parameters.Children.Add(demoHint);
        var motors = new StackPanel { Spacing = 8 };
        motors.Children.Add(Card("左侧马达（%）", "低频震动强度。", "\uE7FC", SliderReadout(left, "{0:0}%")));
        motors.Children.Add(Card("右侧马达（%）", "高频震动强度。", "\uE7FC", SliderReadout(right, "{0:0}%")));
        parameters.Children.Add(motors);
        var triggers = new StackPanel { Spacing = 8 };
        triggers.Children.Add(Card("扳机选择", "选择要试播的 L2 或 R2。", "\uE945", side));
        triggers.Children.Add(Card("扳机起始区段", "数值越大，扳机需要按得越深才出现效果。", "\uE945", SliderReadout(start)));
        var endRow = Card("扳机结束区段", "超过这一段，阻力会释放。", "\uE945", SliderReadout(end));
        triggers.Children.Add(endRow);
        triggers.Children.Add(Card("扳机力度", "从 1 到 8 调整阻力或震动强度。", "\uE945", SliderReadout(strength)));
        var frequencyRow = Card("震动频率（Hz）", "调整扳机震动的节奏。", "\uE945", SliderReadout(frequency));
        triggers.Children.Add(frequencyRow);
        parameters.Children.Add(triggers);
        var durationRow = Card("试播时长（秒）", null, "\uE823", SliderReadout(duration, "{0:0.0}"));
        parameters.Children.Add(durationRow);
        previewParameters = new ContentControl { Content = parameters, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        PageContent.Children.Add(previewParameters);
        SetAvailability(previewParameters, supported, "此设备没有兼容的手柄输出接口。");

        PreviewKind mode = PreviewKind.Rumble;
        void UpdateMode()
        {
            bool needsUsb = mode == PreviewKind.DualSenseAudio && session?.Kind == ConnectionKind.Bluetooth;
            demoHint.Text = T(needsUsb ? UsbOrDongleOnly : "通过 USB 或支持四声道输出的 DS5 Dongle 体验左右交替的轻触、回弹与重击。");
            previewNeedsUsb = needsUsb;
            UpdatePreviewControls();
            motors.Visibility = VisibilityFor(mode == PreviewKind.Rumble);
            durationRow.Visibility = motors.Visibility;
            demoHint.Visibility = VisibilityFor(mode == PreviewKind.DualSenseAudio);
            triggers.Visibility = VisibilityFor(mode is not (PreviewKind.Rumble or PreviewKind.DualSenseAudio));
            bool detent = mode == PreviewKind.Detent;
            start.Maximum = detent ? 7 : 9;
            start.Minimum = detent ? 2 : 0;
            start.Value = Math.Clamp(start.Value, start.Minimum, start.Maximum);
            end.Minimum = Math.Clamp(start.Value + 1, 3, 8);
            end.Value = Math.Clamp(end.Value, end.Minimum, end.Maximum);
            endRow.Visibility = VisibilityFor(detent);
            frequencyRow.Visibility = VisibilityFor(mode == PreviewKind.TriggerVibration);
            if (stopPreviewButton is not null)
                stopPreviewButton.Content = T(mode is PreviewKind.Rumble or PreviewKind.DualSenseAudio ? "停止效果" : "暂停");
        }
        start.ValueChanged += (_, _) =>
        {
            if (mode == PreviewKind.Detent && !double.IsNaN(start.Value))
            {
                end.Minimum = Math.Clamp(Math.Round(start.Value) + 1, 3, 8);
                end.Value = Math.Clamp(end.Value, end.Minimum, end.Maximum);
            }
        };
        kind.SelectionChanged += (_, _) =>
        {
            if (kind.SelectedItem is not SettingChoice choice)
                return;
            mode = (PreviewKind)choice.Value;
            UpdateMode();
        };
        UpdateMode();

        var keepPlaying = new ToggleSwitch { Header = T("无论焦点是否在窗口上，始终保持播放"),
            IsOn = preferences.KeepTriggerPlaying, MinWidth = 0, OnContent = T("开"), OffContent = T("关") };
        keepPlaying.Toggled += (_, _) =>
        {
            preferences.KeepTriggerPlaying = keepPlaying.IsOn;
            if (previewUsesTrigger && !keepPlaying.IsOn && !windowActive)
                previewCancellation?.Cancel();
            SavePreferences();
        };
        triggers.Children.Add(Card("播放选项", null, "\uE823", keepPlaying));
        var controls = new StackPanel { Spacing = 8 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        playPreviewButton = Button("试播", async (_, _) =>
        {
            var effect = new HapticPreview(mode, (TriggerSide)ValueOf(side), ReadPreviewNumber(left), ReadPreviewNumber(right),
                ReadPreviewNumber(start), ReadPreviewNumber(end), ReadPreviewNumber(strength), ReadPreviewNumber(frequency),
                TimeSpan.FromSeconds(Math.Clamp(duration.Value, .2, 8)));
            await PlayPreviewAsync(effect);
        }, accent: true);
        stopPreviewButton = Button("停止效果", async (_, _) => await StopPreviewAsync());
        UpdateMode();
        buttons.Children.Add(playPreviewButton);
        buttons.Children.Add(stopPreviewButton);
        controls.Children.Add(buttons);
        previewStatus = Secondary("");
        controls.Children.Add(previewStatus);
        PageContent.Children.Add(new Border { Style = ResourceStyle("SettingsCard"), Child = controls });
        UpdatePreviewControls();
    }

    private static Slider PreviewSlider(string name, double minimum, double maximum, double value, double step = 1)
    {
        var input = new Slider { Minimum = minimum, Maximum = maximum, Value = value, StepFrequency = step, Width = 136 };
        AutomationProperties.SetName(input, T(name));
        return input;
    }

    private static int ReadPreviewNumber(Slider input) => (int)Math.Round(Math.Clamp(input.Value, input.Minimum, input.Maximum));

    private async Task PlayPreviewAsync(HapticPreview effect)
    {
        if (busy || windowClosed || page != "debug" || previewWork is not null || session is not { HasOutput: true } current)
            return;
        using var cancellation = new CancellationTokenSource();
        previewCancellation = cancellation;
        previewIsAudio = effect.Kind == PreviewKind.DualSenseAudio;
        previewUsesTrigger = !previewIsAudio && effect.Kind != PreviewKind.Rumble;
        bool keepPlaying = preferences.KeepTriggerPlaying;
        if (previewUsesTrigger && !keepPlaying && !windowActive)
            cancellation.Cancel();
        Task? pendingLight = lightWork;
        Task? pendingXboxRumble = virtualRumbleWork;
        VirtualControllerBridge? activeVirtualController = virtualController;
        Task<DeviceStatus?>? pendingStatus = statusRequest;
        nint ownerWindow = WinRT.Interop.WindowNative.GetWindowHandle(this);
        previewWork = Task.Run(async () =>
        {
            if (pendingLight is not null)
                await pendingLight.ConfigureAwait(false);
            if (pendingXboxRumble is not null)
            {
                try { await pendingXboxRumble.ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
            }
            if (pendingStatus is not null)
            {
                try { await pendingStatus.ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
            }
            if (!cancellation.IsCancellationRequested)
            {
                activeVirtualController?.SyncRumble(false);
                await current.PlayHapticPreviewAsync(effect, ownerWindow, keepPlaying, cancellation.Token).ConfigureAwait(false);
            }
        });
        UpdatePreviewControls();
        try { await previewWork; }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
        {
            if (!windowClosed && !waitingToClose)
                Notify("手柄效果未完成", error.Message, InfoBarSeverity.Warning);
        }
        finally
        {
            previewWork = null;
            previewCancellation = null;
            previewUsesTrigger = false;
            previewIsAudio = false;
            if (!windowClosed && page == "debug")
                UpdatePreviewControls();
        }
    }

    private async Task StopPreviewAsync()
    {
        previewCancellation?.Cancel();
        if (previewWork is not Task pending)
            return;
        try { await pending; }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
    }

    private void UpdatePreviewControls()
    {
        bool playing = previewWork is not null;
        if (playPreviewButton is not null)
            playPreviewButton.IsEnabled = !playing && !previewNeedsUsb && session?.HasOutput == true;
        if (stopPreviewButton is not null)
            stopPreviewButton.IsEnabled = playing;
        if (previewParameters is not null)
            previewParameters.IsEnabled = !playing && session?.HasOutput == true;
        if (previewStatus is not null)
            previewStatus.Text = T(playing ? "正在试播手柄效果…" : "等待试播");
    }
}
