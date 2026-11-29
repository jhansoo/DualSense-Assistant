using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private void RenderShortcuts(DongleSession current)
    {
        if (current.Draft.Shortcuts is not byte[] slots)
        {
            PageContent.Children.Add(Secondary("当前固件不支持配置快捷键槽位。"));
            return;
        }

        string help = current.Draft.Config[14] == 0
            ? "在性能与电源中开启键盘与媒体快捷键接口，然后重连 USB 以启用快捷键。"
            : "选择物理按键作为触发，再指定键盘、媒体或蓝牙断开动作。";
        PageContent.Children.Add(Card("手柄快捷键", help, "\uE765", Button("清空快捷键…", async (_, _) =>
        {
            if (!await ConfirmAsync("清空所有快捷键？", "将停用 9 个槽位。你可以检查后再应用。", "清空快捷键"))
                return;
            for (int slot = 0; slot < Shortcut.Count; slot++)
                Shortcut.Off.Write(slots.AsSpan(slot * Shortcut.Length));
            RenderPage();
        }), "设备可保存 9 个操作。快捷键触发时，原手柄按键仍会生效。只想输出键盘按键时，可以在按键映射中禁用原按键。"));

        for (int index = 0; index < Shortcut.Count; index++)
        {
            int slot = index;
            var value = Shortcut.Read(slots.AsSpan(slot * Shortcut.Length, Shortcut.Length));
            var edit = Button("编辑…", async (_, _) =>
            {
                if (await EditShortcutAsync(current, value, slot + 1) is not Shortcut edited)
                    return;
                edited.Write(slots.AsSpan(slot * Shortcut.Length));
                RenderPage();
            });
            AutomationProperties.SetName(edit, F("编辑快捷键 {0}", slot + 1));
            PageContent.Children.Add(Card(F("快捷键 {0}", slot + 1), value.Describe(), "\uE765", edit));
        }
    }

    private async Task<Shortcut?> EditShortcutAsync(DongleSession current, Shortcut original, int slot)
    {
        var content = new StackPanel { Spacing = 10, Padding = new Thickness(0, 0, 12, 0) };
        var enabled = new ToggleSwitch { Header = T("启用快捷键"), IsOn = original.Enabled, OffContent = T("关"), OnContent = T("开") };
        var gestures = Indexed(Shortcut.GestureNames.Take(current.Layout.HasModifierHold ? 7 : 6));
        var gesture = Choice("触发方式", gestures, original.Enabled ? (int)original.Trigger : 0);
        gesture.Header = T("触发方式");
        var actions = Indexed(Shortcut.ActionNames);
        var action = Choice("动作", actions, (int)original.Action);
        action.Header = T("动作");
        var buttonChoices = Indexed(Shortcut.ButtonNames);
        var first = Choice("第一按键", buttonChoices, original.Enabled ? original.First : 20);
        first.Header = T("第一按键");
        var second = Choice("第二按键", buttonChoices, original.Second < Shortcut.ButtonCount ? original.Second : 17);
        second.Header = T("第二按键");
        var learnFirst = new Button { Content = T("捕捉按键") };
        var learnSecond = new Button { Content = T("捕捉按键") };
        AutomationProperties.SetName(learnFirst, T("从手柄捕捉第一按键"));
        AutomationProperties.SetName(learnSecond, T("从手柄捕捉第二按键"));
        StackPanel firstRow = TriggerRow(first, learnFirst);
        StackPanel secondRow = TriggerRow(second, learnSecond);

        var key = Choice("普通键", Shortcut.KeyChoices, original.Action == ShortcutAction.Keyboard ? original.Key : 0);
        key.Header = T("普通键");
        int mediaValue = original.Action == ShortcutAction.Media ? original.Media : Shortcut.MediaChoices[0].Value;
        var media = Choice("媒体与系统动作", Shortcut.MediaChoices, mediaValue);
        media.Header = T("媒体与系统动作");
        var modifiers = Shortcut.ModifierNames.Select((name, index) => new CheckBox
        {
            Content = T(name),
            IsChecked = original.Action == ShortcutAction.Keyboard && (original.Modifiers & (1 << index)) != 0,
            MinWidth = 0
        }).ToArray();
        var modifierPanel = new Grid { ColumnSpacing = 18 };
        modifierPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        modifierPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int side = 0; side < 2; side++)
        {
            var column = new StackPanel();
            foreach (var modifier in modifiers.Skip(side * 4).Take(4))
                column.Children.Add(modifier);
            Grid.SetColumn(column, side);
            modifierPanel.Children.Add(column);
        }

        var holdHelp = Secondary("两键一起按住触发。松开第二键会释放普通键，第一键继续保持修饰键。");
        var gestureHelp = Secondary("");
        var message = new InfoBar { IsClosable = false };
        content.Children.Add(enabled);
        content.Children.Add(gesture);
        content.Children.Add(gestureHelp);
        content.Children.Add(firstRow);
        content.Children.Add(secondRow);
        content.Children.Add(holdHelp);
        content.Children.Add(action);
        content.Children.Add(key);
        content.Children.Add(modifierPanel);
        content.Children.Add(media);
        content.Children.Add(message);

        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
            Title = F("编辑快捷键 {0}", slot),
            PrimaryButtonText = T("确定"),
            CloseButtonText = T("取消"),
            DefaultButton = ContentDialogButton.Primary,
            Content = content
        };
        Shortcut result = Shortcut.Off;
        bool learning = false;

        void UpdateEditor()
        {
            bool on = enabled.IsOn;
            var trigger = (Gesture)ValueOf(gesture);
            bool hold = Shortcut.IsHold(trigger);
            if (hold)
                action.SelectedIndex = 0;
            bool keyboard = ValueOf(action) == (int)ShortcutAction.Keyboard;
            gesture.Visibility = VisibilityFor(on);
            gestureHelp.Visibility = VisibilityFor(on && trigger != Gesture.ModifierHold);
            gestureHelp.Text = T(trigger switch
            {
                Gesture.Tap => "按一次手柄按键，触发一次操作。",
                Gesture.DoubleTap => "快速按两次同一按键，触发一次操作。",
                Gesture.Chord => "同时按两个按键，触发一次操作。",
                Gesture.DoubleChord => "连续两次按下组合键，触发一次操作。",
                Gesture.Hold => "按住手柄按键时保持键盘按下，松开时释放。",
                Gesture.HoldChord => "同时按住两个手柄按键时保持键盘按下，松开任意一个时释放。",
                _ => ""
            });
            firstRow.Visibility = VisibilityFor(on);
            secondRow.Visibility = VisibilityFor(on && Shortcut.IsChord(trigger));
            action.Visibility = VisibilityFor(on);
            action.IsEnabled = !hold;
            holdHelp.Visibility = VisibilityFor(on && trigger == Gesture.ModifierHold);
            key.Visibility = modifierPanel.Visibility = VisibilityFor(on && keyboard);
            media.Visibility = VisibilityFor(on && ValueOf(action) == (int)ShortcutAction.Media);
            if (!learning)
                message.IsOpen = false;
        }

        async Task LearnAsync(ComboBox target)
        {
            if (learning || session?.Dongle != current)
                return;
            learning = true;
            shortcutInputReading = true;
            SyncInputMonitor();
            Control[] controls = [enabled, gesture, first, second, learnFirst, learnSecond, action, key, media, .. modifiers];
            foreach (var control in controls)
                control.IsEnabled = false;
            dialog.IsPrimaryButtonEnabled = false;
            message.Severity = InfoBarSeverity.Informational;
            message.Title = T("松开手柄，再按一个键");
            message.Message = T("捕捉时短按 ○ 可选中该键，长按 ○ 约一秒可取消捕捉。");
            message.IsOpen = true;
            try
            {
                if (statusRequest is Task<DeviceStatus?> pending)
                {
                    try { await pending; }
                    catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
                }
                if (batteryWork is Task pendingBattery)
                    await pendingBattery;
                if (lightWork is Task pendingLight)
                    await pendingLight;
                target.SelectedIndex = await Task.Run(current.CaptureButton);
                message.Title = F("已捕捉 {0}", T(Shortcut.ButtonNames[target.SelectedIndex]));
                message.Message = "";
                message.Severity = InfoBarSeverity.Success;
            }
            catch (OperationCanceledException)
            {
                message.Title = T("已取消按键捕捉");
                message.Message = "";
                message.Severity = InfoBarSeverity.Informational;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
            {
                message.Title = T("按键捕捉未完成");
                message.Message = error.Message;
                message.Severity = InfoBarSeverity.Warning;
            }
            finally
            {
                foreach (var control in controls)
                    control.IsEnabled = true;
                action.IsEnabled = !Shortcut.IsHold((Gesture)ValueOf(gesture));
                dialog.IsPrimaryButtonEnabled = true;
                learning = false;
                shortcutInputReading = false;
                SyncInputMonitor();
            }
        }

        enabled.Toggled += (_, _) => UpdateEditor();
        gesture.SelectionChanged += (_, _) => UpdateEditor();
        action.SelectionChanged += (_, _) => UpdateEditor();
        learnFirst.Click += async (_, _) => await LearnAsync(first);
        learnSecond.Click += async (_, _) => await LearnAsync(second);
        dialog.Closing += (_, args) => args.Cancel = learning;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            byte modifierMask = 0;
            for (int i = 0; i < modifiers.Length; i++)
                if (modifiers[i].IsChecked == true)
                    modifierMask |= (byte)(1 << i);
            result = enabled.IsOn ? Shortcut.Create((Gesture)ValueOf(gesture), (byte)ValueOf(first), (byte)ValueOf(second),
                (ShortcutAction)ValueOf(action), modifierMask, (byte)ValueOf(key), (ushort)ValueOf(media)) : Shortcut.Off;
            if (result.ValidationError(current.Layout.HasModifierHold) is string error)
            {
                args.Cancel = true;
                message.Title = T("检查快捷键配置");
                message.Message = T(error);
                message.Severity = InfoBarSeverity.Error;
                message.IsOpen = true;
            }
        };

        UpdateEditor();
        dialogOpen = true;
        try { return await ShowGalaxyDialogAsync(dialog) == ContentDialogResult.Primary ? result : null; }
        finally { dialogOpen = false; }
    }

    private static int ValueOf(ComboBox choice) => ((SettingChoice)choice.SelectedItem).Value;

    private static Visibility VisibilityFor(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private static StackPanel TriggerRow(ComboBox choice, Button capture)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        capture.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(choice);
        row.Children.Add(capture);
        return row;
    }
}
