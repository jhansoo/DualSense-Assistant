using System.Buffers.Binary;
using System.Numerics;

namespace DS5Dongle.Settings;

internal static class DualShockReport
{
    public static void Fill(Span<byte> report, ControllerFrame? frame, byte counter)
    {
        // ViGEm expects the 63-byte USB payload without the HID report ID.
        report.Clear();
        report[0] = frame?.LeftX ?? 128;
        report[1] = frame?.LeftY ?? 128;
        report[2] = frame?.RightX ?? 128;
        report[3] = frame?.RightY ?? 128;
        int buttons = frame?.Buttons ?? 0;
        int direction = buttons & 0xFF;
        int hat = direction == 0 ? 8 : BitOperations.TrailingZeroCount((uint)direction);
        report[4] = (byte)(hat | ((buttons >> 4) & 0xF0));
        report[5] = (byte)(buttons >> 12);
        report[6] = (byte)((counter << 2) | ((buttons >> 20) & 3));
        report[7] = frame?.LeftTrigger ?? 0;
        report[8] = frame?.RightTrigger ?? 0;
        BinaryPrimitives.WriteUInt16LittleEndian(report[9..], (ushort)(Environment.TickCount64 * 375 / 2));
        if (frame is { HasMotion: true })
        {
            WriteAxes(report[12..], frame.Gyro);
            WriteAxes(report[18..], frame.Acceleration);
        }
        // A neutral touch packet releases contacts when the physical input becomes unavailable.
        report[32] = 1;
        report[33] = counter;
        WriteContact(report[34..], frame?.Finger1);
        WriteContact(report[38..], frame?.Finger2);
    }

    public static int? ReadVibration(IEnumerable<byte> data)
    {
        Span<byte> prefix = stackalloc byte[6];
        int count = 0;
        foreach (byte value in data)
        {
            prefix[count++] = value;
            if (count == prefix.Length)
                return prefix[0] == 5 && (prefix[1] & 1) != 0 ? prefix[5] | (prefix[4] << 8) : null;
        }
        return null;
    }

    private static void WriteAxes(Span<byte> destination, SensorAxes axes)
    {
        BinaryPrimitives.WriteInt16LittleEndian(destination, axes.X);
        BinaryPrimitives.WriteInt16LittleEndian(destination[2..], axes.Y);
        BinaryPrimitives.WriteInt16LittleEndian(destination[4..], axes.Z);
    }

    private static void WriteContact(Span<byte> destination, TouchContact? contact)
    {
        if (contact is not TouchContact point)
        {
            destination[0] = 0x80;
            return;
        }
        int x = Math.Clamp(point.X, 0, TouchContact.Width - 1);
        int y = Math.Clamp(point.Y, 0, TouchContact.Height - 1) * 942 / (TouchContact.Height - 1);
        destination[0] = (byte)(point.Id & 0x7F);
        destination[1] = (byte)x;
        destination[2] = (byte)((x >> 8) | (y << 4));
        destination[3] = (byte)(y >> 4);
    }
}
