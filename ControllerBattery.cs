using System.Buffers.Binary;

namespace DS5Dongle.Settings;

internal readonly record struct BatteryReading(int Percent, bool Powered, bool Charging, uint SensorTime)
{
    public static BatteryReading? Read(HidInterface device)
    {
        using var hid = new WindowsHid(device, readOnly: true);
        byte[] buffer = hid.ReadInput(TimeSpan.FromMilliseconds(400));
        ReadOnlySpan<byte> input = buffer;
        if (device.IsBluetooth && input.Length > 0 && input[0] == 0x31)
            input = input[1..];
        else if (device.IsBluetooth || input.Length == 0 || input[0] != 0x01)
            return null;
        if (input.Length < 55)
            return null;

        // USBGetStateData offsets, plus byte zero for the HID report ID.
        uint timestamp = BinaryPrimitives.ReadUInt32LittleEndian(input[28..]);
        int power = input[53] >> 4;
        int level = input[53] & 0x0F;
        if (timestamp == 0 || power > 2 || (level > 10 && power != 2))
            return null;
        bool powered = power is 1 or 2 || (input[54] & 0x78) != 0;
        return new BatteryReading(power == 2 ? 100 : level * 10, powered, power == 1, timestamp);
    }
}

