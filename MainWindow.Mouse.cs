using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private readonly TouchpadMouse touchpadMouse = new();
    private TextBlock? mouseState;
    private MouseStateCard? mouseStateCard;

    private void RenderMouseSettings()
    {
        bool supported = session?.HasExtendedInput == true;
        string description = preferences.PsCaptureEnabled ? "PS 键当前用于捕获。关闭 PS 键捕获后可用它切换鼠标模拟。" :
            "开启总开关后，按一下 PS 键打开或关闭鼠标模拟。";
        AppToggle("启用鼠标模拟", description, "\uE962", preferences.MouseEnabled, enabled =>
        {
            preferences.MouseEnabled = enabled;
            StopMouseSimulation();
            SyncInputMonitor();
        }, supported, UsbOrDongleOnly);
        mouseState = Readout("");
        mouseStateCard = new MouseStateCard { Content = Card("鼠标模拟状态", null, "\uE946", mouseState),
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        UpdateMouseState();
        PageContent.Children.Add(mouseStateCard);
        var sensitivity = PreviewSlider("触摸板速度", 10, 100, preferences.MouseSensitivity);
        sensitivity.IsEnabled = supported;
        sensitivity.ValueChanged += (_, args) =>
        {
            preferences.MouseSensitivity = (int)args.NewValue;
            SavePreferences();
        };
        var card = Card("触摸板速度", null, "\uE9D9", SliderReadout(sensitivity, "{0:0}%"));
        SetAvailability(card, supported, UsbOrDongleOnly);
        PageContent.Children.Add(card);
        PageContent.Children.Add(Secondary("在触控板上滑动以移动光标。单指按下触控板为左键，双指按下为右键。按住触控板并滑动可以拖动。"));
        if (session?.Dongle is not null)
            PageContent.Children.Add(Secondary("通过 DS5Dongle 连接时，请保留 PS 键和触控板按键的原始映射。"));
    }

    private void ReadMouseInput(ControllerFrame? frame, int presses)
    {
        bool wasActive = touchpadMouse.Active;
        touchpadMouse.Read(frame, presses, preferences.MouseSensitivity / 100.0, !preferences.PsCaptureEnabled);
        if (wasActive != touchpadMouse.Active)
        {
            RefreshPadHints();
            UpdateMouseState();
        }
    }

    private void StopMouseSimulation()
    {
        bool wasActive = touchpadMouse.Active;
        touchpadMouse.Stop();
        if (wasActive && !windowClosed) RefreshPadHints();
        UpdateMouseState();
    }

    private void UpdateMouseState()
    {
        if (page == "mouse" && mouseState is not null && mouseStateCard is not null)
        {
            bool enabled = preferences.MouseEnabled && session?.HasExtendedInput == true;
            mouseState.Text = T(!enabled ? "N/A" : touchpadMouse.Active ? "鼠标模拟已开启" :
                preferences.PsCaptureEnabled ? "PS 键捕获已开启" : "按 PS 键开启");
            mouseState.IsTextSelectionEnabled = enabled;
            mouseStateCard.SetState(enabled);
        }
    }

    private sealed class MouseStateCard : ContentControl
    {
        private readonly InputCursor forbidden = InputSystemCursor.Create(InputSystemCursorShape.UniversalNo);

        public void SetState(bool enabled)
        {
            ProtectedCursor = enabled ? null : forbidden;
            Opacity = enabled ? 1 : .5;
        }
    }
}
