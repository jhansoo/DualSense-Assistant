using System.Buffers.Binary;

namespace DS5Dongle.Settings;

internal readonly record struct SensorAxes(short X, short Y, short Z);
internal readonly record struct TouchContact(int X, int Y, int Id)
{
    public const int Width = 1920;
    public const int Height = 1080;

    public static TouchContact? Parse(ReadOnlySpan<byte> finger)
    {
        if ((finger[0] & 0x80) != 0)
            return null;
        return new TouchContact(finger[1] | ((finger[2] & 0x0F) << 8), (finger[2] >> 4) | (finger[3] << 4), finger[0] & 0x7F);
    }
}

internal sealed record ControllerFrame(int Buttons, byte LeftX, byte LeftY, byte RightX, byte RightY,
    byte LeftTrigger, byte RightTrigger, SensorAxes Gyro, SensorAxes Acceleration,
    TouchContact? Finger1, TouchContact? Finger2, uint SensorTimestamp, long ReceivedAt, bool HasMotion)
{
    public static ControllerFrame? Parse(ReadOnlySpan<byte> report, bool bluetooth = false)
    {
        if (report.Length == 0)
            return null;
        if (bluetooth && report[0] == 1 && report.Length >= 10)
        {
            int buttons = Shortcut.DecodeButtons(report[5], report[6], report[7] & 0x03);
            return new(buttons, report[1], report[2], report[3], report[4], report[8], report[9],
                default, default, null, null, 0, Environment.TickCount64, false);
        }
        if (bluetooth && report[0] == 0x31)
            report = report[1..];
        else if (bluetooth || report[0] != 1)
            return null;
        if (report.Length < 41)
            return null;
        // DS5Dongle USBGetStateData starts after the report ID. The firmware names its gyro order X, Z, Y.
        uint timestamp = BinaryPrimitives.ReadUInt32LittleEndian(report[28..]);
        var gyro = new SensorAxes(ReadAxis(report, 16), ReadAxis(report, 20), ReadAxis(report, 18));
        var acceleration = new SensorAxes(ReadAxis(report, 22), ReadAxis(report, 24), ReadAxis(report, 26));
        return new ControllerFrame(Shortcut.DecodeButtons(report[8], report[9], report[10]), report[1], report[2], report[3], report[4],
            report[5], report[6], gyro, acceleration, TouchContact.Parse(report[33..]), TouchContact.Parse(report[37..]),
            timestamp, Environment.TickCount64, true);
    }

    private static short ReadAxis(ReadOnlySpan<byte> report, int offset) => BinaryPrimitives.ReadInt16LittleEndian(report[offset..]);
}

internal sealed class ControllerInputMonitor : IDisposable
{
    private volatile bool stopping;
    private volatile ControllerFrame? latest;
    private volatile string? failure;
    private int latchedButtons;
    public HidInterface Device { get; }
    public Task Completion { get; }
    public string? Failure => failure;
    public event Action<ControllerInputMonitor, ControllerFrame>? FrameReceived;

    public ControllerInputMonitor(HidInterface device)
    {
        Device = device;
        Completion = Task.Run(Monitor);
    }

    public (ControllerFrame? Frame, int Presses) ReadLatest()
    {
        int presses = Interlocked.Exchange(ref latchedButtons, 0);
        ControllerFrame? current = latest;
        return current is not null && Environment.TickCount64 - current.ReceivedAt <= 1500 ? (current, presses) : (null, 0);
    }

    public void Dispose() => stopping = true;

    private void Monitor()
    {
        try
        {
            using var hid = new WindowsHid(Device, readOnly: true);
            var bytes = new byte[Device.InputLength];
            uint? lastTimestamp = null;
            int lastButtons = -1;
            while (!stopping)
            {
                int size;
                try { size = hid.ReadInput(bytes, TimeSpan.FromMilliseconds(180)); }
                catch (TimeoutException) { continue; }
                if (ControllerFrame.Parse(bytes.AsSpan(0, size), Device.IsBluetooth) is not ControllerFrame frame)
                    continue;
                // The dongle may repeat its last Bluetooth packet at the USB polling interval.
                if (frame.HasMotion && frame.SensorTimestamp == lastTimestamp && frame.Buttons == lastButtons)
                    continue;
                lastButtons = frame.Buttons;
                lastTimestamp = frame.HasMotion ? frame.SensorTimestamp : null;
                Interlocked.Or(ref latchedButtons, frame.Buttons);
                latest = frame;
                FrameReceived?.Invoke(this, frame);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
        {
            if (!stopping)
                failure = error.Message;
        }
    }
}

internal enum PreviewKind { Rumble, Resistance, TriggerVibration, Detent, DualSenseAudio }
internal enum TriggerSide { Both, Left, Right }

internal readonly record struct HapticPreview(PreviewKind Kind, TriggerSide Side, int LeftMotor, int RightMotor,
    int StartZone, int EndZone, int Strength, int Frequency, TimeSpan Duration)
{
    public void FillOutput(Span<byte> report, bool playing)
    {
        if (Kind == PreviewKind.DualSenseAudio)
        {
            // Select audio haptics for the sample, then reset compatible vibration to zero.
            report[1] = playing ? (byte)0x02 : (byte)0x03;
            return;
        }
        if (Kind == PreviewKind.Rumble)
        {
            report[1] = 0x03; // Select compatible vibration and enable the two motors.
            report[3] = playing ? (byte)Math.Round(RightMotor * 255 / 100.0) : (byte)0;
            report[4] = playing ? (byte)Math.Round(LeftMotor * 255 / 100.0) : (byte)0;
            return;
        }

        if (Side is TriggerSide.Both or TriggerSide.Right)
        {
            report[1] |= 0x04;
            FillTrigger(report.Slice(11, 11), playing);
        }
        if (Side is TriggerSide.Both or TriggerSide.Left)
        {
            report[1] |= 0x08;
            FillTrigger(report.Slice(22, 11), playing);
        }
    }

    private void FillTrigger(Span<byte> trigger, bool playing)
    {
        if (!playing)
        {
            trigger[0] = 0x05;
            return;
        }
        int force = Math.Clamp(Strength, 1, 8) - 1;
        if (Kind == PreviewKind.Detent)
        {
            trigger[0] = 0x25;
            int start = Math.Clamp(StartZone, 2, 7);
            int end = Math.Clamp(EndZone, start + 1, 8);
            BinaryPrimitives.WriteUInt16LittleEndian(trigger[1..], (ushort)((1 << start) | (1 << end)));
            trigger[3] = (byte)force;
            return;
        }

        int firstZone = Math.Clamp(StartZone, 0, 9);
        uint zoneStrength = 0;
        for (int zone = firstZone; zone < 10; zone++)
            zoneStrength |= (uint)force << (zone * 3);
        trigger[0] = Kind == PreviewKind.TriggerVibration ? (byte)0x26 : (byte)0x21;
        BinaryPrimitives.WriteUInt16LittleEndian(trigger[1..], (ushort)(0x03FF & (0x03FF << firstZone)));
        BinaryPrimitives.WriteUInt32LittleEndian(trigger[3..], zoneStrength);
        if (Kind == PreviewKind.TriggerVibration)
            trigger[9] = (byte)Math.Clamp(Frequency, 1, 120);
    }
}
