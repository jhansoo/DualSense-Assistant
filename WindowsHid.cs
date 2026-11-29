using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DS5Dongle.Settings;

internal enum ConnectionKind { Usb, Dongle, Bluetooth }

internal sealed record HidInterface(string Path, string Model, int InputLength, int FeatureLength, int OutputLength,
    bool IsDongle, bool IsBluetooth, ulong BluetoothAddress);

internal sealed class HidException(string operation, int code)
    : IOException(L10n.Format("{0}失败（Windows {1}：{2}）", L10n.Text(operation), code, new Win32Exception(code).Message))
{
    public bool DeviceRemoved => code is 2 or 6 or 31 or 433 or 1167;
}

internal sealed unsafe class WindowsHid : IDisposable
{
    private const uint ReadWriteAccess = 0xC0000000;
    private const uint ReadAccess = 0x80000000;
    private const uint Overlapped = 0x40000000;
    private const uint GetFeatureIoctl = 0x000B0192;
    private const int IoPending = 997;
    private const int HidSuccess = 0x00110000;
    private readonly SafeFileHandle handle;
    private readonly EventWaitHandle completed = new(false, EventResetMode.ManualReset);
    private readonly HidInterface device;

    public WindowsHid(HidInterface device, bool readOnly = false)
    {
        this.device = device;
        handle = Open(device.Path, readOnly ? ReadAccess : ReadWriteAccess, Overlapped);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            Dispose();
            throw new HidException("打开 USB HID 设备", error);
        }
    }

    public static IReadOnlyList<HidInterface> Enumerate()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint result = CM_Get_Device_Interface_List_SizeW(out uint length, ref hidGuid, null, 0);
            if (result != 0)
                throw new IOException(L10n.Format("无法枚举 USB HID 设备（配置管理器 0x{0:X}）。", result));

            var multiString = new char[checked((int)length)];
            fixed (char* buffer = multiString)
                result = CM_Get_Device_Interface_ListW(ref hidGuid, null, buffer, length, 0);
            if (result == 0x1A) // The interface list grew between the two calls.
                continue;
            if (result != 0)
                throw new IOException(L10n.Format("无法读取 USB HID 设备列表（配置管理器 0x{0:X}）。", result));

            return new string(multiString).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(Describe).OfType<HidInterface>().ToArray();
        }
        throw new IOException(L10n.Text("USB 设备列表正在变化，请再次查找设备。"));
    }

    private static HidInterface? Describe(string path)
    {
        using var metadata = Open(path, 0, 0);
        var attributes = new HidAttributes { Size = (uint)Marshal.SizeOf<HidAttributes>() };
        if (metadata.IsInvalid || !HidD_GetAttributes(metadata, ref attributes) || attributes.Vendor != 0x054C ||
            attributes.Product is not (0x0CE6 or 0x0DF2) || !HidD_GetPreparsedData(metadata, out nint preparsed))
            return null;
        string model = attributes.Product == 0x0CE6 ? "DualSense" : "DualSense Edge";

        try
        {
            if (HidP_GetCaps(preparsed, out var caps) != HidSuccess || caps.UsagePage != 1 ||
                caps.Usage != 5 || caps.InputReportByteLength < 10)
                return null;
            uint node = GetInterfaceNode(path);
            ulong address = FindBluetoothAddress(node);
            bool bluetooth = address != 0 || SupportsReport(preparsed, 0, 0x31, caps.InputReportByteLength)
                || path.Contains("bthenum", StringComparison.OrdinalIgnoreCase)
                || path.Contains("vid&0002", StringComparison.OrdinalIgnoreCase)
                || caps.InputReportByteLength == 78;
            bool dongle = !bluetooth && SupportsReport(preparsed, 2, 0xF8, caps.FeatureReportByteLength)
                && SupportsReport(preparsed, 2, 0xF7, caps.FeatureReportByteLength);
            if (bluetooth && address == 0)
                address = ReadBluetoothAddress(metadata);
            return new HidInterface(path, model, caps.InputReportByteLength, caps.FeatureReportByteLength,
                caps.OutputReportByteLength, dongle, bluetooth, address);
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    private static uint GetInterfaceNode(string path)
    {
        var instanceId = new DevicePropertyKey { Category = new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), Id = 256 };
        char* name = stackalloc char[256];
        uint length = 256 * sizeof(char);
        return CM_Get_Device_Interface_PropertyW(path, ref instanceId, out uint type, (byte*)name, ref length, 0) == 0 && type == 0x12
            && CM_Locate_DevNodeW(out uint node, name, 0) == 0 ? node : 0;
    }

    public static Guid GetControllerContainer(string path) => GetDeviceContainer(GetInterfaceNode(path));

    public static Guid GetAudioContainer(string endpointId)
    {
        string instanceId = $@"SWD\MMDEVAPI\{endpointId}";
        fixed (char* instance = instanceId)
            return CM_Locate_DevNodeW(out uint node, instance, 0) == 0 ? GetDeviceContainer(node) : Guid.Empty;
    }

    private static Guid GetDeviceContainer(uint node)
    {
        if (node == 0)
            return Guid.Empty;
        var key = new DevicePropertyKey { Category = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), Id = 2 };
        Guid container = default;
        uint size = (uint)sizeof(Guid);
        return CM_Get_DevNode_PropertyW(node, ref key, out uint type, (byte*)&container, ref size, 0) == 0 && type == 13
            ? container : Guid.Empty;
    }

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, ref DevicePropertyKey key, out uint type,
        byte* data, ref uint size, uint flags);

    private static ulong FindBluetoothAddress(uint node)
    {
        char* name = stackalloc char[256];
        const string prefix = @"BTHENUM\DEV_";
        for (int depth = 0; node != 0 && depth < 8; depth++)
        {
            if (CM_Get_Device_IDW(node, name, 256, 0) == 0)
            {
                ReadOnlySpan<char> id = new string(name);
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && id.Length > prefix.Length + 12
                    && id[prefix.Length + 12] == '\\'
                    && ulong.TryParse(id.Slice(prefix.Length, 12), System.Globalization.NumberStyles.HexNumber, null, out ulong address))
                    return address;
            }
            if (CM_Get_Parent(out uint parent, node, 0) != 0)
                break;
            node = parent;
        }
        return 0;
    }

    private static bool SupportsReport(nint preparsed, int type, byte id, int length)
    {
        if (length == 0)
            return false;
        var bytes = new byte[length];
        fixed (byte* report = bytes)
            return HidP_InitializeReportForID(type, id, preparsed, report, (uint)length) == HidSuccess;
    }

    private static ulong ReadBluetoothAddress(SafeFileHandle handle)
    {
        Span<char> serial = stackalloc char[64];
        serial.Clear();
        fixed (char* buffer = serial)
            if (!HidD_GetSerialNumberString(handle, buffer, (uint)(serial.Length * sizeof(char))))
                return 0;
        string hex = new string(serial).TrimEnd('\0').Replace(":", "").Replace("-", "");
        return hex.Length == 12 && ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out ulong address)
            ? address : 0;
    }

    public byte[] GetFeature(byte reportId, int timeoutMilliseconds = 3000)
    {
        if (device.FeatureLength < 2)
            throw new InvalidDataException(L10n.Text("此设备没有兼容的手柄输出接口。"));
        var report = new byte[device.FeatureLength];
        report[0] = reportId;
        int received = Transfer(report, reportId, TimeSpan.FromMilliseconds(timeoutMilliseconds));
        if (received < 2 || report[0] != reportId)
            throw new InvalidDataException(L10n.Format("HID 报文 0x{0:X2} 的响应无效。", reportId));
        return report[1..received];
    }

    public void SetFeature(byte reportId, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > 63)
            throw new ArgumentOutOfRangeException(nameof(payload));
        var report = new byte[device.FeatureLength];
        report[0] = reportId;
        payload.CopyTo(report.AsSpan(1));
        fixed (byte* buffer = report)
        {
            if (!HidD_SetFeature(handle, buffer, (uint)report.Length))
                throw new HidException(L10n.Format("发送 HID 报文 0x{0:X2}", reportId), Marshal.GetLastPInvokeError());
        }
    }

    public byte[] ReadInput(TimeSpan timeout)
    {
        var report = new byte[device.InputLength];
        int received = Transfer(report, null, timeout);
        return report[..received];
    }

    public int ReadInput(byte[] report, TimeSpan timeout) => Transfer(report, null, timeout);

    public void FlushInput() => HidD_FlushQueue(handle);

    public void WriteOutput(byte[] report)
    {
        if (report.Length != device.OutputLength)
            throw new ArgumentException(nameof(report));
        if (Transfer(report, null, TimeSpan.FromMilliseconds(600), output: true) != report.Length)
            throw new IOException(L10n.Text("手柄输出报文未完整发送。"));
    }

    private int Transfer(byte[] report, byte? feature, TimeSpan timeout, bool output = false)
    {
        string operation = feature is byte id ? L10n.Format("读取 HID 报文 0x{0:X2}", id)
            : L10n.Text(output ? "写入手柄输出" : "读取手柄输入");
        completed.Reset();
        var state = new OverlappedState { Event = completed.SafeWaitHandle.DangerousGetHandle() };
        fixed (byte* buffer = report)
        {
            bool ok;
            if (feature.HasValue)
                ok = DeviceIoControl(handle, GetFeatureIoctl, buffer, (uint)report.Length, buffer, (uint)report.Length, out _, &state);
            else if (output)
                ok = WriteFile(handle, buffer, (uint)report.Length, out _, &state);
            else
                ok = ReadFile(handle, buffer, (uint)report.Length, out _, &state);
            if (!ok)
            {
                int error = Marshal.GetLastPInvokeError();
                if (error != IoPending)
                    throw new HidException(operation, error);
                if (!completed.WaitOne(timeout))
                {
                    CancelIoEx(handle, &state);
                    // Keep both the pinned buffer and OVERLAPPED alive through cancellation.
                    GetOverlappedResult(handle, &state, out _, true);
                    throw new TimeoutException(L10n.Format("{0}超时。", operation));
                }
            }
            if (!GetOverlappedResult(handle, &state, out uint count, false))
                throw new HidException(operation, Marshal.GetLastPInvokeError());
            return checked((int)Math.Min(count, (uint)report.Length));
        }
    }

    public void Dispose()
    {
        handle.Dispose();
        completed.Dispose();
    }

    private static SafeFileHandle Open(string path, uint access, uint flags) =>
        CreateFileW(path, access, 3, 0, 3, flags, 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct DevicePropertyKey { public Guid Category; public uint Id; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes
    {
        public uint Size;
        public ushort Vendor, Product, Version;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidCaps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        private fixed ushort otherFields[27];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OverlappedState
    {
        public nuint Internal, InternalHigh;
        public uint Offset, OffsetHigh;
        public nint Event;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid guid, string? instance, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string? instance, char* buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_PropertyW(string path, ref DevicePropertyKey property, out uint type, byte* buffer, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint node, char* instance, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Device_IDW(uint node, char* instance, uint capacity, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HidAttributes attributes);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetSerialNumberString(SafeFileHandle device, char* buffer, uint length);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out nint data);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint data, out HidCaps caps);
    [DllImport("hid.dll")]
    private static extern int HidP_InitializeReportForID(int type, byte id, nint data, byte* report, uint length);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle device, byte* buffer, uint length);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FlushQueue(SafeFileHandle device);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint sharing, nint security,
        uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte* input, uint inputLength,
        byte* output, uint outputLength, out uint returned, OverlappedState* state);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle device, byte* buffer, uint length, out uint read, OverlappedState* state);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(SafeFileHandle device, byte* buffer, uint length, out uint written, OverlappedState* state);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle device, OverlappedState* state, out uint returned, bool wait);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle device, OverlappedState* state);
}
