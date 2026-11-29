using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace DS5Dongle.Settings;

internal sealed record FirmwareLayout(int ConfigLength, bool HasButtonTables, bool HasDockSleep,
    bool HasUacLock, bool HasModifierHold)
{
    public static FirmwareLayout Detect(string version, int reportLength, bool hasButtons)
    {
        bool padded = reportLength >= 60;
        if (!hasButtons)
        {
            if (reportLength is 19 or 20 || padded && IsLegacyVersion(version))
                return new(reportLength == 20 ? 20 : 19, false, false, false, false);
            throw new InvalidDataException(L10n.Text("此固件的配置格式无法识别。请使用固件对应版本的配置工具。"));
        }

        if (reportLength is not (24 or 25) && !padded)
            throw new InvalidDataException(L10n.Format("此固件使用了未知配置长度（{0} 字节）。", reportLength));

        bool knownStable = version.TrimStart('v', 'V').Equals("0.8.0", StringComparison.OrdinalIgnoreCase);
        bool knownNew = version.TrimStart('v', 'V').StartsWith("0.8.1", StringComparison.OrdinalIgnoreCase)
            || version.StartsWith("f00b2f7", StringComparison.OrdinalIgnoreCase);
        bool extended = !knownStable && (reportLength == 25 || knownNew);
        // A padded response on an unversioned build may still contain newer tail bytes.
        // Round-trip those bytes without exposing unconfirmed features.
        int size = reportLength == 24 || knownStable ? 24 : 25;
        return new(size, true, extended, extended, extended);
    }

    public static bool IsLegacyVersion(string version) => version.TrimStart('v', 'V').StartsWith("0.7.", StringComparison.OrdinalIgnoreCase);
}

internal sealed record DeviceStatus(int? Signal, bool? Microphone, bool? Speaker);

internal sealed record DeviceSettings(byte[] Config, byte[]? Remap, byte[]? Shortcuts)
{
    public DeviceSettings Copy() => new((byte[])Config.Clone(),
        Remap is null ? null : (byte[])Remap.Clone(), Shortcuts is null ? null : (byte[])Shortcuts.Clone());

    public bool Matches(DeviceSettings other) => Config.AsSpan().SequenceEqual(other.Config)
        && Remap.AsSpan().SequenceEqual(other.Remap) && Shortcuts.AsSpan().SequenceEqual(other.Shortcuts);
}

internal sealed class DongleSession
{
    private const byte CommandReport = 0xF6;
    private const byte ConfigReport = 0xF7;
    private const byte VersionReport = 0xF8;
    private const byte StatusReport = 0xF9;
    private const byte RemapReport = 0xFA;
    private const byte ShortcutReport = 0xFB;
    private const int ConfigVersion = 5;
    private readonly byte[] usbConfigAtConnection;

    public HidInterface Device { get; }
    public string Version { get; }
    public FirmwareLayout Layout { get; }
    public DeviceSettings Live { get; private set; }
    public DeviceSettings Draft { get; private set; }
    public bool HasDraft => !Draft.Matches(Live);
    public bool NeedsSave { get; private set; }
    public bool NeedsReconnect => new[] { 10, 12, 13, 14, 17 }
        .Any(index => Live.Config[index] != usbConfigAtConnection[index]);

    private DongleSession(HidInterface device, string version, FirmwareLayout layout, DeviceSettings state)
    {
        Device = device;
        Version = version;
        Layout = layout;
        Live = state;
        Draft = state.Copy();
        usbConfigAtConnection = (byte[])state.Config.Clone();
    }

    public static DongleSession Connect(HidInterface device)
    {
        using var hid = new WindowsHid(device);
        string version = ReadVersion(hid);
        byte[] body = hid.GetFeature(ConfigReport);
        ValidateConfig(body);

        byte[]? remap = null;
        byte[]? shortcuts = null;
        bool clearlyLegacy = body.Length is 19 or 20 || FirmwareLayout.IsLegacyVersion(version);
        if (!clearlyLegacy)
        {
            remap = ReadRemap(hid);
            shortcuts = ReadShortcuts(hid);
        }

        FirmwareLayout layout = FirmwareLayout.Detect(version, body.Length, remap is not null);
        return new(device, version, layout, new(body[..layout.ConfigLength], remap, shortcuts));
    }

    public void Reload()
    {
        using var hid = OpenVerified();
        var state = new DeviceSettings(ReadConfig(hid), Layout.HasButtonTables ? ReadRemap(hid) : null,
            Layout.HasButtonTables ? ReadShortcuts(hid) : null);
        Live = state;
        Draft = state.Copy();
    }

    public bool Apply(bool save)
    {
        using var hid = OpenVerified();
        bool adjusted = false;
        if (!Live.Config.AsSpan().SequenceEqual(Draft.Config))
        {
            byte[] requested = MergeEdits(Live.Config, Draft.Config, ReadConfig(hid), config: true);
            byte[] command = [0x01, .. requested];
            Send(hid, CommandReport, command);
            NeedsSave = true;
            byte[] received = ReadConfig(hid);
            adjusted |= !received.AsSpan().SequenceEqual(requested);
            Live = Live with { Config = received };
            Draft = Draft with { Config = (byte[])received.Clone() };
        }
        if (Live.Remap is byte[] previousRemap && Draft.Remap is byte[] draftRemap &&
            !previousRemap.AsSpan().SequenceEqual(draftRemap))
        {
            byte[] requested = MergeEdits(previousRemap, draftRemap, ReadRemap(hid));
            Send(hid, RemapReport, requested);
            NeedsSave = true;
            byte[] received = ReadRemap(hid);
            adjusted |= !received.AsSpan().SequenceEqual(requested);
            Live = Live with { Remap = received };
            Draft = Draft with { Remap = (byte[])received.Clone() };
        }
        if (Live.Shortcuts is byte[] previousShortcuts && Draft.Shortcuts is byte[] draftShortcuts &&
            !previousShortcuts.AsSpan().SequenceEqual(draftShortcuts))
        {
            byte[] requested = MergeEdits(previousShortcuts, draftShortcuts, ReadShortcuts(hid), Shortcut.Length);
            if (!Shortcut.AllValid(requested, Layout.HasModifierHold))
                throw new InvalidDataException(L10n.Text("有快捷键不符合当前固件的规则。请检查后再应用。"));
            Send(hid, ShortcutReport, requested);
            NeedsSave = true;
            byte[] received = ReadShortcuts(hid);
            adjusted |= !received.AsSpan().SequenceEqual(requested);
            Live = Live with { Shortcuts = received };
            Draft = Draft with { Shortcuts = (byte[])received.Clone() };
        }
        if (save)
        {
            Send(hid, CommandReport, [0x02]);
            // The firmware exposes no flash completion result over HID. Read RAM
            // afterwards to verify the dongle is still responsive.
            ReadConfig(hid);
            NeedsSave = false;
        }
        return adjusted;
    }

    public DeviceStatus? ReadStatus()
    {
        using var hid = new WindowsHid(Device);
        byte[] payload;
        try { payload = hid.GetFeature(StatusReport); }
        catch (HidException error) when (!error.DeviceRemoved) { return null; }
        catch (InvalidDataException) { return null; }

        var rssi = unchecked((sbyte)payload[0]);
        bool validAudio = payload.Length >= 2 && (payload[1] & 0xFC) == 0x80;
        return new(rssi < 0 ? rssi : null, validAudio ? (payload[1] & 1) != 0 : null,
            validAudio ? (payload[1] & 2) != 0 : null);
    }

    public void ReconnectUsb()
    {
        using var hid = OpenVerified();
        // Re-enumeration can close the handle during the transfer.
        try { hid.SetFeature(CommandReport, [0x03]); }
        catch (HidException error) when (error.DeviceRemoved) { }
    }

    public int CaptureButton()
    {
        using var hid = OpenVerified();
        byte[] remap = ReadRemap(hid);
        var clock = Stopwatch.StartNew();
        Send(hid, CommandReport, [0x05, 0x01]);
        hid.FlushInput();
        TimeSpan window = TimeSpan.FromMilliseconds(4800);
        bool neutral = false;
        int circle = remap[Shortcut.CircleButton];
        TimeSpan? circlePressed = null;
        while (clock.Elapsed < window)
        {
            byte[] report;
            TimeSpan remaining = window - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
                break;
            try { report = hid.ReadInput(remaining); }
            catch (TimeoutException) { break; }
            if (report.Length < 11 || report[0] != 1)
                continue;
            int[] pressed = Shortcut.PressedButtons(report);
            if (pressed.Length == 0)
            {
                neutral = true;
                if (circlePressed is not null)
                    return ResolvePhysicalButton(circle);
            }
            if (!neutral || pressed.Length != 1)
                continue;

            int reported = pressed[0];
            if (reported == circle)
            {
                circlePressed ??= clock.Elapsed;
                if (clock.Elapsed - circlePressed >= TimeSpan.FromMilliseconds(900))
                    throw new OperationCanceledException();
                continue;
            }
            return ResolvePhysicalButton(reported);
        }
        throw new TimeoutException(L10n.Text("未在 5 秒内捕捉到单个按键。先松开手柄按键再试，或直接从列表选择。"));

        int ResolvePhysicalButton(int reported)
        {
            int[] sources = Enumerable.Range(0, Shortcut.ButtonCount).Where(i => remap[i] == reported).ToArray();
            if (sources.Length != 1)
                throw new InvalidDataException(L10n.Text("这个输出对应多个物理按键或没有对应的物理按键。请在列表中直接选择。"));
            return sources[0];
        }
    }

    public void StageConfigDefaults()
    {
        int length = Layout.HasDockSleep ? 25 : Math.Min(24, Layout.ConfigLength);
        CreateConfigDefaults().AsSpan(0, length).CopyTo(Draft.Config);
    }

    public static byte[] CreateConfigDefaults() =>
        [5, 0, 0, 128, 63, 100, 100, 2, 30, 0, 1, 48, 2, 0, 0, 0, 0, 0, 0, 0, 255, 0, 0, 0, 0];

    public WindowsHid OpenVerified()
    {
        var hid = new WindowsHid(Device);
        try
        {
            if (ReadVersion(hid) != Version)
                throw new InvalidDataException(L10n.Text("设备固件已变化，请断开后重新连接。"));
            return hid;
        }
        catch
        {
            hid.Dispose();
            throw;
        }
    }

    public static bool RespondsToFirmwareQuery(HidInterface device)
    {
        try
        {
            using var hid = new WindowsHid(device);
            _ = ReadVersion(hid, timeoutMilliseconds: 400);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
        {
            return false;
        }
    }

    private static string ReadVersion(WindowsHid hid, int timeoutMilliseconds = 3000)
    {
        byte[] report = hid.GetFeature(VersionReport, timeoutMilliseconds);
        string version = Encoding.ASCII.GetString(report).Split('\0')[0].Trim();
        if (!Regex.IsMatch(version, @"\A(?:v?\d+\.\d+\.\d+(?:[-+][0-9a-z.-]+)?|[0-9a-f]{7,40}|dev)\z", RegexOptions.IgnoreCase))
            throw new InvalidDataException(L10n.Text("这台设备没有返回可识别的 DS5Dongle 固件版本。"));
        return version;
    }

    private byte[] ReadConfig(WindowsHid hid)
    {
        byte[] data = hid.GetFeature(ConfigReport);
        ValidateConfig(data);
        if (data.Length < Layout.ConfigLength)
            throw new InvalidDataException(L10n.Text("设备返回的配置报文比连接时短，请重新连接。"));
        return data[..Layout.ConfigLength];
    }

    private static void ValidateConfig(byte[] data)
    {
        if (data.Length < 19 || data[0] != ConfigVersion ||
            BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(1)) is not (>= 1.0f and <= 2.0f) ||
            data[7] > 7 || data[8] > 60 || data[10] > 3 || data[11] is < 16 or > 128 || data[12] > 2)
            throw new InvalidDataException(L10n.Text("设备返回了未知或损坏的配置。请确认当前选择的是 DS5Dongle。"));
    }

    private static byte[] ReadRemap(WindowsHid hid)
    {
        byte[] data = hid.GetFeature(RemapReport);
        if (data.Length < Shortcut.ButtonCount + 1 || data.Take(Shortcut.ButtonCount + 1).Any(value => value > Shortcut.ButtonCount))
            throw new InvalidDataException(L10n.Text("设备返回了无效的按键映射。"));
        return data[..(Shortcut.ButtonCount + 1)];
    }

    private static byte[] ReadShortcuts(WindowsHid hid)
    {
        byte[] data = hid.GetFeature(ShortcutReport);
        if (data.Length != Shortcut.Length * Shortcut.Count || !Shortcut.AllValid(data, modifierHold: true))
            throw new InvalidDataException(L10n.Text("设备返回了无效的快捷键数据。"));
        return data;
    }

    private static void Send(WindowsHid hid, byte report, byte[] payload)
    {
        hid.SetFeature(report, payload);
        Thread.Sleep(50); // Allow TinyUSB to dispatch SET_REPORT before the read barrier.
    }

    private static byte[] MergeEdits(byte[] previous, byte[] edited, byte[] current, int stride = 1, bool config = false)
    {
        for (int offset = 0; offset < previous.Length;)
        {
            int length = config && offset == 1 ? 4 : stride;
            if (!previous.AsSpan(offset, length).SequenceEqual(edited.AsSpan(offset, length)))
                edited.AsSpan(offset, length).CopyTo(current.AsSpan(offset, length));
            offset += length;
        }
        return current;
    }
}
