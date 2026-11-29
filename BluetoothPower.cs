using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DS5Dongle.Settings;

internal static class BluetoothPower
{
    public static void Disconnect(ulong address)
    {
        if (address == 0)
            throw new ArgumentOutOfRangeException(nameof(address));

        const uint disconnectDevice = 0x0041000C;
        var parameters = new RadioSearch { Size = (uint)Marshal.SizeOf<RadioSearch>() };
        nint search = BluetoothFindFirstRadio(ref parameters, out SafeFileHandle radio);
        if (search == 0)
        {
            int error = Marshal.GetLastPInvokeError();
            radio?.Dispose();
            throw new IOException(new Win32Exception(error).Message);
        }
        try
        {
            int error;
            do
            {
                using (radio)
                {
                    if (DeviceIoControl(radio, disconnectDevice, ref address, sizeof(ulong), 0, 0, out _, 0))
                        return;
                    error = Marshal.GetLastPInvokeError();
                }
            } while (BluetoothFindNextRadio(search, out radio));
            radio?.Dispose();
            throw new IOException(new Win32Exception(error).Message);
        }
        finally { BluetoothFindRadioClose(search); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RadioSearch { public uint Size; }

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern nint BluetoothFindFirstRadio(ref RadioSearch parameters, out SafeFileHandle radio);
    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindNextRadio(nint search, out SafeFileHandle radio);
    [DllImport("bthprops.cpl")]
    private static extern bool BluetoothFindRadioClose(nint search);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref ulong input, uint inputSize,
        nint output, uint outputSize, out uint returned, nint overlapped);
}
