using System.Runtime.InteropServices;

namespace DS5Dongle.Settings;

internal static class KeyboardShortcut
{
    internal enum Key : ushort
    {
        R = 0x13,
        G = 0x22,
        LeftAlt = 0x38,
        F1 = 0x3B,
        F9 = 0x43,
        PrintScreen = 0xE037,
        LeftWindows = 0xE05B
    }

    internal static bool Send(params Key[] chord)
    {
        var inputs = CreateInputs(chord);
        int sent = SendInputs(inputs);
        // Release any modifier or key that went down if Windows only accepted part of the chord.
        int held = Math.Min(sent, inputs.Length - sent);
        if (held > 0)
            SendInputs(inputs[^held..]);
        return sent == inputs.Length;
    }

    internal static async Task<bool> SendCaptureAsync(params Key[] chord)
    {
        var inputs = CreateInputs(chord);
        int pressed = SendInputs(inputs[..chord.Length]);
        if (pressed == 0)
            return false;

        var releases = inputs[^pressed..];
        int released;
        try
        {
            // Keep a real key-down interval for overlays that sample keyboard state once per frame.
            if (pressed == chord.Length)
                await Task.Delay(75).ConfigureAwait(false);
        }
        finally
        {
            released = SendInputs(releases);
            if (released < releases.Length)
                released += SendInputs(releases[released..]);
        }
        return pressed == chord.Length && released == pressed;
    }

    private static Input[] CreateInputs(Key[] chord)
    {
        var inputs = new Input[chord.Length * 2];
        for (int index = 0; index < chord.Length; index++)
        {
            inputs[index] = new Input(chord[index], released: false);
            inputs[inputs.Length - 1 - index] = new Input(chord[index], released: true);
        }
        return inputs;
    }

    private static int SendInputs(Input[] inputs) =>
        (int)SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)]
    private struct Input(Key key, bool released)
    {
        private uint type = 1;
        private InputData data = new()
        {
            Keyboard = new KeyInput
            {
                Scan = (ushort)((ushort)key & 0xFF),
                Flags = 0x0008u | ((ushort)key > 0xFF ? 0x0001u : 0) | (released ? 0x0002u : 0)
            }
        };
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyInput Keyboard;
        [FieldOffset(0)] private MouseInput mouseLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public ushort VirtualKey, Scan;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
}
