using System.Buffers.Binary;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private bool CanEditConfig => session?.Dongle is not null;

    private void RenderAudio(byte[] config, FirmwareLayout layout)
    {
        Section("手柄反馈", "调整 HD 震动强度和自适应扳机反馈。");
        float gain = BinaryPrimitives.ReadSingleLittleEndian(config.AsSpan(1));
        var slider = new Slider { Minimum = 1, Maximum = 2, StepFrequency = 0.05, SmallChange = 0.05,
            LargeChange = 0.1, Width = 150, Value = gain, Header = $"{gain:0.00}×", IsThumbToolTipEnabled = true, IsEnabled = CanEditConfig };
        AutomationProperties.SetName(slider, T("触觉反馈增益"));
        slider.ValueChanged += (_, args) =>
        {
            slider.Header = $"{args.NewValue:0.00}×";
            BinaryPrimitives.WriteSingleLittleEndian(config.AsSpan(1), (float)args.NewValue);
            UpdateActions();
        };
        PageContent.Children.Add(Card("触觉反馈增益", "调节 HD 震动强度。", "\uE7FC", slider, "触觉增益默认为 1.0 倍。"));
        NumberSetting(config, 18, "自适应扳机力度减弱", "0 为自动。数值越大，扳机阻力越低。", "\uE945", 0, 10);

        Section("音频路由与增益", "设置手柄的音频输入、输出、扬声器增益和蓝牙音频缓冲。扬声器与耳机的音量可在 Windows 声音设置中调节。");
        ChoiceSetting(config, 7, "扬声器增益", "自动模式由游戏控制增益。", "\uE767", Indexed(["自动", "1", "2", "3", "4", "5", "6", "7"]));
        if (layout.HasButtonTables)
        {
            var routing = Indexed(["自动", "内置", "耳机接口", "禁用"]);
            ChoiceSetting(config, 15, "麦克风输入", "选择手柄的麦克风来源。", "\uE720", routing);
            ChoiceSetting(config, 16, "音频输出", "选择扬声器或耳机接口。", "\uE767", routing);
        }
        else
        {
            ToggleSetting(config, 15, "禁用麦克风", "关闭手柄音频输入。", "\uE720");
            ToggleSetting(config, 16, "禁用扬声器与耳机", "关闭手柄的音频输出。", "\uE767");
        }
        if (config.Length > 19)
        {
            var lockModes = Indexed(layout.HasUacLock ? ["关闭", "游戏与软件（HID）", "系统音量（UAC）"] : ["关闭", "游戏与软件（HID）"]);
            ChoiceSetting(config, 19, "忽略音量更改", "选择固件忽略的音量与静音控制来源。", "\uE74F", lockModes);
        }
        var shortBuffer = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false,
            Title = T("音频缓冲较短"), Message = T("长度低于 32 时，双包模式可能造成卡顿。可以开启单包模式。") };
        shortBuffer.ActionButton = Button("开启单包模式", (_, _) =>
        {
            config[22] = 1;
            RenderPage();
        });
        shortBuffer.ActionButton.IsEnabled = CanEditConfig;
        void UpdateBufferNotice() => shortBuffer.IsOpen = layout.HasButtonTables && config[11] < 32 && config[22] == 0;
        NumberSetting(config, 11, "音频缓冲区长度", "较短的缓冲区可降低延迟，也更容易出现卡顿。", "\uE8D6", 16, 128, UpdateBufferNotice);
        if (layout.HasButtonTables)
        {
            ChoiceSetting(config, 22, "蓝牙音频封包", "缓冲区很小时可尝试单包模式。", "\uE968", Indexed(["双包", "单包"]), UpdateBufferNotice);
            UpdateBufferNotice();
            PageContent.Children.Add(shortBuffer);
        }
    }

    private void RenderPerformance(byte[] config, FirmwareLayout layout)
    {
        Section("USB 兼容性", "选择 USB 上报频率以及 Windows 识别到的设备模式。");
        var rates = Indexed(layout.HasButtonTables ? ["250 Hz", "500 Hz", "1000 Hz", "实时"] : ["250 Hz", "500 Hz", "实时"]);
        ChoiceSetting(config, 10, "手柄轮询率", "更改后需要重连 USB。", "\uE945", rates);
        ChoiceSetting(config, 12, "手柄模式", "更改后需要重连 USB。", "\uE7FC", Indexed(["DualSense", "DualSense Edge", "自动"]));
        ToggleSetting(config, 13, "启用 USB 序列号", "让 Windows 跨 USB 端口识别同一适配器。更改后需要重连 USB。", "\uE946");
        if (layout.HasButtonTables)
            ToggleSetting(config, 14, "启用键盘与媒体快捷键接口", "为快捷键提供 USB HID 接口。更改后需要重连 USB。", "\uE765");
        else
            ToggleSetting(config, 14, "启用 PS 快捷键", "启用旧固件的 Xbox Game Bar 快捷键。", "\uE7FC");

        Section("电源与指示灯", "设置闲置断开、充电底座、Pico 指示灯和 USB 唤醒。");
        NumberSetting(config, 8, "闲置断开（分钟）", "0 为关闭。", "\uE823", 0, 60);
        ToggleSetting(config, 17, "用 PS 键唤醒电脑", "允许从支持 USB 唤醒的睡眠状态唤醒。", "\uE7E8");
        ToggleSetting(config, 9, "关闭板载 LED", "低电量时，固件仍可用 LED 闪烁提示。", "\uE706");
        if (layout.HasButtonTables)
            ToggleSetting(config, 23, "入座充电时断开手柄", "检测到充电底座后断开手柄的蓝牙连接。", "\uE702");
        if (layout.HasDockSleep)
            ToggleSetting(config, 24, "入座充电时让电脑睡眠", "检测到充电底座后，向 Windows 发送睡眠键。", "\uE708");

        if (layout.HasButtonTables)
        {
            Section("状态 GPIO", "用开发板的 GPIO 输出手柄连接状态或连接脉冲。");
            var pins = new[] { new SettingChoice(255, "禁用") }.Concat(Enumerable.Range(0, 48).Select(pin => new SettingChoice(pin, $"GPIO {pin}")));
            ChoiceSetting(config, 20, "输出引脚", "选择开发板上可用的引脚。固件会拒绝占用或保留的引脚。", "\uE950", pins);
            ChoiceSetting(config, 21, "输出模式", "控制手柄连接时的 GPIO 电平。", "\uE9E9", Indexed(["连接时为高电平", "连接时脉冲 200 ms"]));
        }
    }

    private void NumberSetting(byte[] config, int offset, string title, string help, string glyph, int min, int max, Action? afterChange = null)
    {
        var box = PreviewSlider(title, min, max, config[offset]);
        box.IsEnabled = CanEditConfig;
        box.ValueChanged += (_, args) =>
        {
            byte value = (byte)Math.Clamp(Math.Round(args.NewValue), min, max);
            config[offset] = value;
            afterChange?.Invoke();
            UpdateActions();
        };
        PageContent.Children.Add(Card(title, help, glyph, SliderReadout(box), FieldHelp(offset, config, help)));
    }

    private void ToggleSetting(byte[] config, int offset, string title, string help, string glyph)
    {
        var toggle = new ToggleSwitch { IsOn = config[offset] != 0, OffContent = T("关"), OnContent = T("开"), MinWidth = 0,
            IsEnabled = CanEditConfig };
        AutomationProperties.SetName(toggle, T(title));
        toggle.Toggled += (_, _) =>
        {
            config[offset] = toggle.IsOn ? (byte)1 : (byte)0;
            UpdateActions();
        };
        PageContent.Children.Add(Card(title, help, glyph, toggle, FieldHelp(offset, config, help)));
    }

    private void ChoiceSetting(byte[] config, int offset, string title, string help, string glyph, IEnumerable<SettingChoice> options,
        Action? afterChange = null)
    {
        var box = Choice(title, options, config[offset]);
        box.IsEnabled = CanEditConfig;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is SettingChoice selected)
            {
                config[offset] = (byte)selected.Value;
                afterChange?.Invoke();
                UpdateActions();
            }
        };
        PageContent.Children.Add(Card(title, help, glyph, box, FieldHelp(offset, config, help)));
    }

    private static string FieldHelp(int offset, byte[] config, string fallback) => offset switch
    {
        7 => "增益用于提高内置扬声器的输出音量。设为自动（0）时，由支持的游戏设置。耳机和扬声器的系统音量请在 Windows 声音设置中调节。",
        8 => "手柄长时间没有操作时自动断开。单位是分钟，0 表示关闭。",
        9 => "关闭 Pico 的常亮指示灯。手柄电量过低时，固件仍可能让 Pico 指示灯闪烁。",
        10 when config.Length >= 24 => "1000 Hz 固定为 1 毫秒上报一次。实时模式收到手柄数据便立即转发，可能导致陀螺仪读数抖动。网页推荐使用 500 Hz。修改后重连 USB。",
        10 => "实时模式收到手柄数据便立即转发，可能导致陀螺仪读数抖动。网页推荐使用 500 Hz。修改后重连 USB。",
        11 => "这个缓冲区用于 HD 震动、扬声器和耳机。越小延迟越低，也越容易卡顿。调大可以提高稳定性。",
        12 => "选择适配器在 USB 侧报告为 DualSense 或 DualSense Edge。自动模式随连接的手柄型号选择。修改后重连 USB。",
        14 or 13 => fallback,
        15 or 16 when config.Length >= 24 => "0 自动，1 内置，2 耳机接口，3 禁用。",
        17 => "启用通过 USB 唤醒电脑。开启后，即使手柄休眠或断开，适配器也会为唤醒保留 USB 接口。",
        18 => "0 由游戏自动决定。数值越高，削弱的自适应扳机反馈越多。实际变化取决于游戏和扳机效果。",
        19 when config.Length >= 24 => "HID 会忽略游戏或软件的音量和静音指令。支持 UAC 的固件可改为忽略系统音量指令。",
        19 => "忽略游戏或软件的音量设置。",
        20 => "Pico 2 W 可用 GPIO 2–22 和 26–28。GPIO 0/1 留给 UART，23/24/25/29 为板载硬件保留。255 表示禁用。其他开发板请查看引脚定义。",
        22 => "默认每个蓝牙包发送两帧音频。单包模式每包发一帧，适合缓冲长度低于 32 的情况。",
        _ => fallback
    };
}
