using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private const int SquareKey = 1 << 8, ConfirmKey = 1 << Shortcut.CrossButton,
        BackKey = 1 << Shortcut.CircleButton, TouchKey = 1 << 21;
    private static readonly ConditionalWeakTable<Button, RoutedEventHandler> padActions = new();
    private ContentDialog? padDialog;
    private ComboBox? padPicker;
    private int lastPadKeys, padDirection, pickerIndex;
    private bool padReady, usingPad;
    private long padRepeatAt, padBackSince, lastPadAction;
    private const int PadHintTimeoutMs = 10000;

    // Keep the two cursors independent of WinUI focus. A ScrollViewer, title search
    // or template child can receive keyboard focus during a layout pass.
    private bool padInMenu = true;
    private Control? padMenuItem, padOption;
    private string? padPage;
    private int padOptionIndex = -1;

    private void TrackPadInputSource(UIElement host, bool attach)
    {
        PointerEventHandler handler = OnDirectPointer;
        foreach (var routedEvent in new[] { UIElement.PointerMovedEvent, UIElement.PointerPressedEvent, UIElement.PointerWheelChangedEvent })
        {
            if (attach) host.AddHandler(routedEvent, handler, true);
            else host.RemoveHandler(routedEvent, handler);
        }
        if (attach) host.PreviewKeyDown += OnDirectKey;
        else host.PreviewKeyDown -= OnDirectKey;
    }

    private void OnDirectPointer(object sender, PointerRoutedEventArgs args)
    {
        // A layout change under a stationary pointer also generates a move event.
        if (usingPad && !args.IsGenerated) EndPadNavigation();
    }

    private void OnDirectKey(object sender, KeyRoutedEventArgs args)
    {
        // HID is the single source for gamepad input, including when emulation is enabled.
        if (args.OriginalKey is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickRight ||
            args.Key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickRight)
            args.Handled = true;
        else if (usingPad) EndPadNavigation();
    }

    private void EndPadNavigation()
    {
        usingPad = false;
        ResetPadInput();
        RefreshPadHints();
    }

    private void PreparePadPage()
    {
        if (padPage != page || session is null)
        {
            padPage = page;
            padMenuItem = null;
            padOptionIndex = -1;
        }
        padOption = null;
        if (session is null) padInMenu = true;
        RefreshPadHints();
        if (usingPad && !padInMenu && page != "debug") QueuePadOptions();
    }

    private void RefreshPadHints()
    {
        if (windowClosed) return;
        if (!windowActive || session is null || !preferences.ControllerNavigation)
            usingPad = false;
        bool show = usingPad && Environment.TickCount64 - lastPadAction < PadHintTimeoutMs;
        PadFooter.Visibility = VisibilityFor(show);
        PadHints.Children.Clear();
        if (!show) return;

        bool compact = PadFooter.ActualWidth is > 0 and < 620;
        void Hint(string resource, string label)
        {
            var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            pair.Children.Add((UIElement)((DataTemplate)PadFooter.Resources[resource]).LoadContent());
            if (!compact || page == "debug")
                pair.Children.Add(new TextBlock { Text = T(label), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            ToolTipService.SetToolTip(pair, T(label));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(pair, T(label));
            PadHints.Children.Add(pair);
        }
        if (page == "debug" && padDialog is null)
        {
            Hint("PadCircle", "长按返回");
            return;
        }
        if (padDialog is null)
        {
            Hint("PadSquare", "菜单 / 选项");
            if (!touchpadMouse.Active) Hint("PadTouch", "游戏库");
        }
        Hint("PadCircle", "返回");
        Hint("PadCross", "确认");
    }

    private void ResetPadInput()
    {
        padReady = false;
        lastPadKeys = padDirection = 0;
        padBackSince = padRepeatAt = 0;
        padPicker = null;
        if (!windowActive && usingPad)
        {
            usingPad = false;
            RefreshPadHints();
        }
    }

    private void ReadPadNavigation(ControllerFrame? frame, int presses)
    {
        if (!preferences.ControllerNavigation || frame is null || !windowActive || busy || waitingToClose ||
            shortcutInputReading || !AppWindow.IsVisible || Environment.TickCount64 - frame.ReceivedAt > 300)
        {
            if (padReady) ResetPadInput();
            if (usingPad && (frame is null || !windowActive || !preferences.ControllerNavigation)) EndPadNavigation();
            return;
        }
        long now = frame.ReceivedAt;
        // Let the hint strip disappear without changing either navigation cursor.
        if (usingPad && PadFooter.Visibility == Visibility.Visible && now - lastPadAction >= PadHintTimeoutMs)
            RefreshPadHints();
        int keys = frame.Buttons;
        int pressed = (keys | presses) & ~lastPadKeys;
        lastPadKeys = keys;
        if (!padReady)
        {
            // Don't carry a held button into the window or across a mouse takeover.
            padReady = (keys & (SquareKey | BackKey | TouchKey | ConfirmKey | 255)) == 0 &&
                Math.Abs(frame.LeftX - 128) < 52 && Math.Abs(frame.LeftY - 128) < 52;
            return;
        }
        if (page == "debug" && !dialogOpen)
        {
            if ((keys & BackKey) == 0) padBackSince = 0;
            else if (padBackSince == 0)
            {
                padBackSince = lastPadAction = now;
                usingPad = true;
                RefreshPadHints();
            }
            else if (now - padBackSince >= 950)
            {
                ResetPadInput();
                SelectPage(DevicePage);
                FocusPadRail();
            }
            return;
        }
        padBackSince = 0;
        if (dialogOpen && padDialog is null) return;
        int direction = PadDirection(frame, presses);
        bool repeat = direction != 0 && (direction != padDirection || now >= padRepeatAt);
        if (repeat) padRepeatAt = now + (direction == padDirection ? 115 : 365);
        padDirection = direction;
        int actions = SquareKey | BackKey | ConfirmKey;
        if (!touchpadMouse.Active && !dialogOpen) actions |= TouchKey;
        if (!repeat && (pressed & actions) == 0) return;

        try
        {
            lastPadAction = now;
            if (usingPad && PadFooter.Visibility == Visibility.Collapsed) RefreshPadHints();
            if (!usingPad)
            {
                usingPad = true;
                RefreshPadHints();
                var focus = FocusManager.GetFocusedElement(Root.XamlRoot) as Control;
                padInMenu = focus is null || !IsPadDescendant(focus, PageContent);
                if (!padInMenu) padOption = focus;
                else padMenuItem = focus is GalaxyNavButton ? focus : null;
            }
            if (padPicker is { IsLoaded: true, IsDropDownOpen: true } picker)
            {
                if ((pressed & (ConfirmKey | BackKey | SquareKey)) != 0)
                {
                    picker.IsDropDownOpen = false;
                    if ((pressed & ConfirmKey) != 0 && pickerIndex >= 0 && pickerIndex < picker.Items.Count)
                        picker.SelectedIndex = pickerIndex;
                    padPicker = null;
                    if (!dialogOpen && (pressed & SquareKey) != 0) FocusPadRail();
                    else if (picker.IsLoaded) FocusPadControl(picker);
                }
                else if (repeat) MovePadPicker(picker, direction);
                return;
            }
            padPicker = null;
            if (padDialog is not null)
            {
                if ((pressed & BackKey) != 0) padDialog.Hide();
                else NavigatePadDialog(pressed, repeat ? direction : 0);
                return;
            }
            if ((pressed & BackKey) != 0)
            {
                if (page == "licenses") OnWorkspaceBack(LicenseBack, new RoutedEventArgs());
                else if (padInMenu) SelectPage(DevicePage);
                FocusPadRail();
                return;
            }
            if ((pressed & TouchKey) != 0 && !touchpadMouse.Active)
            {
                OpenPadPage(GameLibraryPage);
                return;
            }
            if ((pressed & SquareKey) != 0)
            {
                if (padInMenu) EnterPadOptions();
                else FocusPadRail();
                return;
            }

            bool confirm = (pressed & ConfirmKey) != 0;
            if (padInMenu)
            {
                Control[] links = [PaneToggle, .. sidebarItems.Where(item => item.IsEnabled && item.Visibility == Visibility.Visible)];
                Control current = padMenuItem is not null && links.Contains(padMenuItem) ? padMenuItem : CurrentPadMenu();
                if (confirm || direction == 2)
                {
                    if (current is GalaxyNavButton nav) OpenPadPage(nav);
                    else if (confirm) OnPaneToggleRequested(PaneToggle, new RoutedEventArgs());
                    return;
                }
                int index = Array.IndexOf(links, current);
                if (direction is 1 or 3) index += direction == 1 ? -1 : 1;
                padMenuItem = links[Math.Clamp(index, 0, links.Length - 1)];
                FocusPadControl(padMenuItem);
                return;
            }

            var options = PadOptions();
            int at = padOption is null ? -1 : options.IndexOf(padOption);
            if (at < 0)
            {
                FocusPadOption(options);
                return;
            }
            Control selected = options[at];
            if (confirm) ActivatePadOption(selected);
            else if (repeat && !AdjustPadValue(selected, direction))
            {
                var next = NextPadOption(options, at, direction);
                FocusPadOption(options, next);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // A dialog, flyout or page was replaced while focus was moving.
            ResetPadInput();
        }
    }

    private Control CurrentPadMenu() => sidebarItems.FirstOrDefault(item => item.IsChecked == true) ?? DevicePage;

    private void FocusPadRail()
    {
        padInMenu = true;
        padMenuItem ??= CurrentPadMenu();
        FocusPadControl(padMenuItem);
    }

    private void OpenPadPage(GalaxyNavButton item)
    {
        if (!item.IsEnabled) return;
        padInMenu = true;
        SelectPage(item);
        padMenuItem = item;
        if (page != "debug") EnterPadOptions();
    }

    private void EnterPadOptions()
    {
        padInMenu = false;
        QueuePadOptions();
    }

    private void QueuePadOptions()
    {
        // Wait for the new templates to be attached, and discard stale work after a switch.
        string requested = page;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!usingPad || padInMenu || page != requested || !windowActive || windowClosed ||
                dialogOpen || busy || session is null) return;
            WorkspacePanel.UpdateLayout();
            FocusPadOption(PadOptions());
        });
    }

    private List<Control> PadOptions()
    {
        var targets = new List<Control>();
        // Search fields and the scrolling host deliberately stay outside the option cursor.
        CollectPadControls(PageContent, targets);
        CollectPadControls(DeviceOverview, targets);
        CollectPadControls(ActionBar, targets);
        CollectPadControls(GameActions, targets);
        return targets;
    }

    private static void CollectPadControls(DependencyObject node, List<Control> targets)
    {
        if (node is UIElement { Visibility: Visibility.Collapsed } || node is Control { IsEnabled: false }) return;
        if (node is ButtonBase or ToggleSwitch or Slider or ComboBox or GridViewItem)
        {
            targets.Add((Control)node);
            return; // Do not expose the template's internal buttons, thumb or presenter.
        }
        if (node is TextBox or AutoSuggestBox or TextBlock or RoundedIcon) return;
        if (node is GridView view)
        {
            targets.AddRange(view.Items.OfType<GridViewItem>().Where(tile => tile.IsEnabled && tile.Visibility == Visibility.Visible));
            return;
        }
        for (int i = 0, count = VisualTreeHelper.GetChildrenCount(node); i < count; ++i)
            CollectPadControls(VisualTreeHelper.GetChild(node, i), targets);
    }

    private void FocusPadOption(List<Control> targets, int index = -1)
    {
        if (targets.Count == 0) return;
        if (index < 0 && padOption is not null) index = targets.IndexOf(padOption);
        if (index < 0) index = padOptionIndex;
        if (index < 0 && page == "games") index = targets.FindIndex(item => item is GridViewItem);
        if (index < 0) index = targets.FindIndex(item => item is not Button { Content: "?" });
        padOptionIndex = Math.Clamp(index, 0, targets.Count - 1);
        padOption = targets[padOptionIndex];
        if (padOption is GridViewItem tile) gameCards?.ScrollIntoView(tile);
        FocusPadControl(padOption);
    }

    private static int NextPadOption(List<Control> options, int at, int direction)
    {
        int step = direction is 1 or 4 ? -1 : 1;
        if (options[at] is GridViewItem current && direction is 1 or 3)
        {
            // Follow the actual wrapping of the cover grid, including an incomplete last row.
            var position = current.TransformToVisual(null).TransformPoint(default);
            int best = at;
            double distance = double.MaxValue;
            for (int i = at + step; i >= 0 && i < options.Count && options[i] is GridViewItem tile; i += step)
            {
                if (!tile.IsLoaded) continue;
                var point = tile.TransformToVisual(null).TransformPoint(default);
                double dy = (point.Y - position.Y) * step;
                if (dy < 1) continue;
                double score = dy * 10000 + Math.Abs(point.X - position.X);
                if (score < distance) (best, distance) = (i, score);
            }
            if (best != at) return best;
            int outside = step < 0 ? options.FindIndex(item => item is GridViewItem) - 1
                : options.FindLastIndex(item => item is GridViewItem) + 1;
            return outside >= 0 && outside < options.Count ? outside : at;
        }
        return Math.Clamp(at + step, 0, options.Count - 1);
    }

    private static bool AdjustPadValue(Control control, int direction)
    {
        if (direction is not (2 or 4)) return false;
        int sign = direction == 2 ? 1 : -1;
        switch (control)
        {
            case Slider slider:
                double step = slider.StepFrequency > 0 ? slider.StepFrequency : slider.SmallChange;
                slider.Value = Math.Clamp(slider.Value + sign * step, slider.Minimum, slider.Maximum);
                return true;
            case ComboBox box when box.Items.Count > 0:
                box.SelectedIndex = Math.Clamp(box.SelectedIndex + sign, 0, box.Items.Count - 1);
                return true;
            case ToggleSwitch toggle:
                toggle.IsOn = sign > 0;
                return true;
            default:
                return false;
        }
    }

    private void MovePadPicker(ComboBox picker, int direction)
    {
        if (picker.Items.Count == 0) return;
        int next = Math.Clamp(pickerIndex + (direction is 2 or 3 ? 1 : -1), 0, picker.Items.Count - 1);
        // Moving the highlight must not apply a language or change the virtual device before confirmation.
        if (picker.ContainerFromIndex(next) is ComboBoxItem item && item.IsEnabled)
        {
            pickerIndex = next;
            FocusPadControl(item);
        }
    }

    private void ActivatePadOption(Control target)
    {
        if (!target.IsEnabled || !target.IsLoaded || target.Visibility != Visibility.Visible) return;
        switch (target)
        {
            case GridViewItem { Tag: InstalledGame game }:
                LaunchGame(game);
                break;
            case ToggleSwitch toggle:
                toggle.IsOn = !toggle.IsOn;
                break;
            case ToggleButton toggle:
                toggle.IsChecked = toggle.IsChecked != true;
                break;
            case ComboBox combo:
                pickerIndex = combo.SelectedIndex;
                padPicker = combo;
                combo.IsDropDownOpen = true;
                break;
            case Button button when padActions.TryGetValue(button, out var action):
                action(button, new RoutedEventArgs());
                break;
            case Slider:
                FocusPadControl(target);
                break;
            default:
                var peer = FrameworkElementAutomationPeer.FromElement(target)
                    ?? FrameworkElementAutomationPeer.CreatePeerForElement(target);
                (peer?.GetPattern(PatternInterface.Invoke) as IInvokeProvider)?.Invoke();
                break;
        }
    }

    private void NavigatePadDialog(int pressed, int direction)
    {
        if (padDialog is null) return;
        var controls = new List<Control>();
        CollectPadControls(padDialog, controls);
        if (controls.Count == 0) return;
        var focus = FocusManager.GetFocusedElement(Root.XamlRoot) as Control;
        int index = focus is null ? -1 : controls.IndexOf(focus);
        if (index < 0) FocusPadControl(controls[0]);
        else if ((pressed & ConfirmKey) != 0) ActivatePadOption(controls[index]);
        else if (direction != 0 && !AdjustPadValue(controls[index], direction))
            FocusPadControl(controls[NextPadOption(controls, index, direction)]);
    }

    private static bool IsPadDescendant(DependencyObject? child, DependencyObject parent)
    {
        for (var node = child; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node == parent) return true;
        return false;
    }

    private static int PadDirection(ControllerFrame frame, int presses)
    {
        int dpad = (frame.Buttons | presses) & 255;
        if ((dpad & 0x83) != 0) return 1;
        if ((dpad & 0x04) != 0) return 2;
        if ((dpad & 0x38) != 0) return 3;
        if ((dpad & 0x40) != 0) return 4;
        int x = frame.LeftX - 128, y = frame.LeftY - 128;
        if (Math.Max(Math.Abs(x), Math.Abs(y)) < 64) return 0;
        return Math.Abs(x) > Math.Abs(y) ? x > 0 ? 2 : 4 : y > 0 ? 3 : 1;
    }

    private void OnPadTargetLoaded(object sender, RoutedEventArgs args)
    {
        var target = (Control)sender;
        target.Loaded -= OnPadTargetLoaded;
        if (usingPad && windowActive && !windowClosed && !dialogOpen &&
            target == (padInMenu ? padMenuItem : padOption))
            FocusPadControl(target);
    }

    private void FocusPadControl(Control control)
    {
        if (!control.IsEnabled) return;
        if (!control.IsLoaded)
        {
            // A page can be measured before its controls have received Loaded.
            control.Loaded -= OnPadTargetLoaded;
            control.Loaded += OnPadTargetLoaded;
            return;
        }
        control.UseSystemFocusVisuals = true;
        control.FocusVisualPrimaryBrush = accentSelectionText;
        control.FocusVisualPrimaryThickness = new Thickness(3);
        control.Focus(FocusState.Keyboard);
        control.StartBringIntoView();
    }
}
