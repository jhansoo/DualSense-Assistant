using System.Buffers.Binary;

namespace DS5Dongle.Settings;

internal enum Gesture { Tap, DoubleTap, Chord, DoubleChord, Hold, HoldChord, ModifierHold }
internal enum ShortcutAction : byte { Keyboard, Disconnect, Media }

internal readonly record struct Shortcut(byte First, byte Second, ShortcutAction Action, byte Modifiers,
    byte Key, ushort Media, byte Flags)
{
    public const int Count = 9;
    public const int Length = 7;
    public const int ButtonCount = 27;
    public const int CrossButton = 9;
    public const int CircleButton = 10;
    public const int PsMask = 1 << 20;
    public const byte Disabled = 0xFF;
    private const byte Tap = 0xFD;
    private const byte DoubleTap = 0xFE;

    public static readonly string[] ButtonNames =
    [
        "方向键 ↑", "方向键 ↗", "方向键 →", "方向键 ↘", "方向键 ↓", "方向键 ↙", "方向键 ←", "方向键 ↖",
        "□ 方块", "× 叉", "○ 圆圈", "△ 三角", "L1", "R1", "L2", "R2", "创建", "选项", "L3", "R3",
        "PS", "触摸板", "静音", "左 Fn", "右 Fn", "左背键", "右背键"
    ];

    public static readonly string[] GestureNames = ["单击", "双击", "组合键", "双击组合键", "按住", "按住组合键", "分离式修饰键保持"];
    public static readonly string[] ActionNames = ["键盘", "断开手柄蓝牙", "媒体与系统控制"];
    public static readonly string[] ModifierNames = ["左 Ctrl", "左 Shift", "左 Alt", "左 Win", "右 Ctrl", "右 Shift", "右 Alt", "右 Win"];
    public static readonly SettingChoice[] MediaChoices =
    [
        new(0xE2, "静音"), new(0xE9, "提高音量"), new(0xEA, "降低音量"), new(0xCD, "播放 / 暂停"),
        new(0xB5, "下一曲"), new(0xB6, "上一曲"), new(0xB7, "停止播放"), new(0x6F, "提高亮度"), new(0x70, "降低亮度")
    ];
    public static readonly SettingChoice[] KeyChoices = CreateKeyChoices();

    public bool Enabled => First != Disabled;
    public Gesture Trigger => Flags switch
    {
        4 => Gesture.ModifierHold,
        2 => Second == Tap ? Gesture.Hold : Gesture.HoldChord,
        1 => Gesture.DoubleChord,
        _ => Second switch { Tap => Gesture.Tap, DoubleTap => Gesture.DoubleTap, _ => Gesture.Chord }
    };

    public static Shortcut Off => new(Disabled, Disabled, 0, 0, 0, 0, 0);

    public static Shortcut Read(ReadOnlySpan<byte> slot) => new(slot[0], slot[1], (ShortcutAction)slot[2],
        slot[3], slot[4], BinaryPrimitives.ReadUInt16LittleEndian(slot[3..]), slot[6]);

    public void Write(Span<byte> slot)
    {
        slot.Clear();
        slot[0] = First;
        slot[1] = Second;
        slot[2] = (byte)Action;
        slot[6] = Flags;
        if (Action == ShortcutAction.Keyboard)
        {
            slot[3] = Modifiers;
            slot[4] = Key;
        }
        if (Action == ShortcutAction.Media)
            BinaryPrimitives.WriteUInt16LittleEndian(slot[3..], Media);
    }

    public static bool IsChord(Gesture gesture) => gesture is Gesture.Chord or Gesture.DoubleChord or Gesture.HoldChord or Gesture.ModifierHold;
    public static bool IsHold(Gesture gesture) => gesture is Gesture.Hold or Gesture.HoldChord or Gesture.ModifierHold;

    public static Shortcut Create(Gesture gesture, byte first, byte second, ShortcutAction action, byte modifiers, byte key, ushort media)
    {
        byte triggerB = IsChord(gesture) ? second : gesture == Gesture.DoubleTap ? DoubleTap : Tap;
        byte flags = gesture switch
        {
            Gesture.DoubleChord => 1,
            Gesture.Hold or Gesture.HoldChord => 2,
            Gesture.ModifierHold => 4,
            _ => 0
        };
        return new(first, triggerB, action, modifiers, key, media, flags);
    }

    public static bool AllValid(byte[] bytes, bool modifierHold)
    {
        for (int offset = 0; offset < bytes.Length; offset += Length)
        {
            if (Read(bytes.AsSpan(offset, Length)).ValidationError(modifierHold) is not null)
                return false;
        }
        return true;
    }

    public string? ValidationError(bool modifierHold)
    {
        if (!Enabled)
            return null;
        if (First >= ButtonCount || Flags is not (0 or 1 or 2 or 4))
            return "选择有效的手柄按键与触发方式。";
        if (IsChord(Trigger) && (Second >= ButtonCount || First == Second || First <= 7 && Second <= 7))
            return "选择两个不同的按钮。两个方向键方向无法组成组合键。";
        if (IsHold(Trigger) && Action != ShortcutAction.Keyboard)
            return "按住触发仅支持键盘动作。";
        if (Flags == 2 && Second == DoubleTap)
            return "双击与按住不能同时使用。";
        if (Trigger == Gesture.ModifierHold && (!modifierHold || Modifiers == 0 || Key < 4))
            return "分离式保持需要兼容固件、至少一个修饰键和一个普通键。";
        return Action switch
        {
            ShortcutAction.Keyboard when Key > 0x73 || (Modifiers == 0 && Key == 0) => "请选择一个键盘键或修饰键。",
            ShortcutAction.Media when Media is 0 or > 0x2FF => "请选择一个媒体或系统控制动作。",
            ShortcutAction.Keyboard or ShortcutAction.Media or ShortcutAction.Disconnect => null,
            _ => "选择有效的快捷键动作。"
        };
    }

    public string Describe()
    {
        if (!Enabled)
            return L10n.Text("未启用");
        string trigger = L10n.Text(ButtonNames[First]);
        if (IsChord(Trigger))
            trigger += $" + {L10n.Text(ButtonNames[Second])}";
        byte modifierMask = Modifiers;
        string output = Action switch
        {
            ShortcutAction.Keyboard => string.Join(" + ", ModifierNames.Where((_, i) => (modifierMask & (1 << i)) != 0).Select(L10n.Text)
                .Concat(Key == 0 ? [] : new[] { ChoiceLabel(KeyChoices, Key) })),
            ShortcutAction.Media => ChoiceLabel(MediaChoices, Media),
            _ => L10n.Text(ActionNames[(int)Action])
        };
        return $"{L10n.Text(GestureNames[(int)Trigger])} · {trigger} → {output}";
    }

    public static int[] PressedButtons(ReadOnlySpan<byte> report)
    {
        int mask = PressedButtonMask(report);
        var pressed = new List<int>();
        for (int button = 0; button < ButtonCount; button++)
            if ((mask & (1 << button)) != 0)
                pressed.Add(button);
        return pressed.ToArray();
    }

    public static int PressedButtonMask(ReadOnlySpan<byte> report)
    {
        if (report.Length < 11 || report[0] != 1)
            return 0;
        return DecodeButtons(report[8], report[9], report[10]);
    }

    internal static int DecodeButtons(int first, int second, int third)
    {
        int direction = first & 0x0F;
        int dpad = direction < 8 ? 1 << direction : 0;
        return dpad | ((first & 0xF0) << 4) | (second << 12) |
            ((third & 0x07) << 20) | ((third & 0xF0) << 19);
    }

    private static string ChoiceLabel(IEnumerable<SettingChoice> choices, int value) =>
        choices.FirstOrDefault(choice => choice.Value == value)?.ToString() ?? $"HID 0x{value:X2}";

    private static SettingChoice[] CreateKeyChoices()
    {
        var labels = new SortedDictionary<int, string> { [0] = "无普通键", [0x65] = "菜单键" };
        for (int i = 0; i < 26; i++)
            labels[0x04 + i] = ((char)('A' + i)).ToString();
        for (int i = 0; i < 10; i++)
            labels[0x1E + i] = ((i + 1) % 10).ToString();
        for (int i = 0; i < 12; i++)
        {
            labels[0x3A + i] = $"F{i + 1}";
            labels[0x68 + i] = $"F{i + 13}";
        }
        string[] punctuation = ["Enter", "Esc", "Backspace", "Tab", "空格", "-", "=", "[", "]", "\\", "#", ";", "'", "`", ",", ".", "/", "Caps Lock"];
        for (int i = 0; i < punctuation.Length; i++)
            labels[0x28 + i] = punctuation[i];
        string[] navigation = ["Print Screen", "Scroll Lock", "Pause", "Insert", "Home", "Page Up", "Delete", "End", "Page Down", "→", "←", "↓", "↑", "Num Lock"];
        for (int i = 0; i < navigation.Length; i++)
            labels[0x46 + i] = navigation[i];
        return labels.Select(pair => new SettingChoice(pair.Key, pair.Value)).ToArray();
    }
}

internal sealed record SettingChoice(int Value, string Label)
{
    public override string ToString() => L10n.Text(Label);
}
