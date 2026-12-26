using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DS5Dongle.Settings;

internal static class ControllerSpeakerConfiguration
{
    private const int QuadMask = 0x33; // Front left/right, back left/right.
    private static readonly Guid EndpointProperties = new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E");
    private static readonly PropertyKey PhysicalSpeakers = new(EndpointProperties, 3);
    private static readonly PropertyKey FullRangeSpeakers = new(EndpointProperties, 6);
    private readonly record struct SpeakerLayout(uint? Physical, uint? FullRange)
    {
        public bool IsFullRangeQuad => Physical == QuadMask && FullRange == QuadMask;
    }

    public static async Task EnableQuadAsync(ControllerSession controller, CancellationToken cancellationToken)
    {
        try
        {
            await ConfigureAsync(controller, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is COMException or InvalidCastException or
            ArgumentException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            throw new IOException(L10n.Text("无法设置四声道。请关闭使用手柄音频的游戏后重试，或打开 Windows 声音设置手动配置。"), error);
        }
    }

    private static async Task ConfigureAsync(ControllerSession controller, CancellationToken cancellationToken)
    {
        Guid container = HapticAudio.ControllerAudioContainer(controller);
        if (container == Guid.Empty)
            throw new IOException(L10n.Text("找不到当前手柄的播放设备。请通过 USB 或支持音频的 DS5 Dongle 连接。"));

        using var devices = new MMDeviceEnumerator();
        var matches = new List<string>();
        foreach (MMDevice endpoint in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (endpoint)
            {
                if (HapticAudio.EndpointContainer(endpoint) == container)
                    matches.Add(endpoint.ID);
            }
        }
        if (matches.Count == 0)
            throw new IOException(L10n.Text("找不到当前手柄的播放设备。请通过 USB 或支持音频的 DS5 Dongle 连接。"));

        // Refuse to change an unrelated endpoint or choose arbitrarily between multiple candidates.
        var candidates = new List<(string Id, WaveFormat Format)>();
        object policyObject = new PolicyConfigClient();
        try
        {
            var policy = (IPolicyConfig)policyObject;
            foreach (string id in matches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var endpoint = devices.GetDevice(id);
                using var client = endpoint.AudioClient;
                WaveFormat current = ReadDeviceFormat(policy, id, false);
                WaveFormat? target = IsQuad(current) ? current
                    : FindSupportedFormat(client, current, ReadDeviceFormat(policy, id, true));
                if (target is not null)
                    candidates.Add((id, target));
            }
            if (candidates.Count != 1)
                throw new IOException(L10n.Text(candidates.Count == 0
                    ? "当前播放设备未提供可用的四声道格式。请确认手柄 USB 音频已启用。"
                    : "检测到多个支持四声道的手柄播放设备。请在 Windows 声音设置中选择要配置的设备。"));

            var (selected, format) = candidates[0];
            cancellationToken.ThrowIfCancellationRequested();
            WaveFormat original = ReadDeviceFormat(policy, selected, false);
            SpeakerLayout previous;
            bool changeFormat;
            using (var endpoint = devices.GetDevice(selected))
            using (var client = endpoint.AudioClient)
            {
                previous = ReadLayout(endpoint);
                changeFormat = !IsQuad(original) || !IsQuad(client.MixFormat);
            }
            if (!changeFormat && previous.IsFullRangeQuad)
                return;

            bool configured = false;
            bool formatWritten = false, physicalWritten = false, fullRangeWritten = false;
            try
            {
                if (changeFormat)
                {
                    SetFormat(policy, selected, format);
                    formatWritten = true;
                }
                // The speaker wizard stores its layout and full-range checkboxes separately
                // from the WASAPI mix format. Set the physical channels before the full-range subset.
                if (formatWritten || previous.Physical != QuadMask)
                {
                    SetMask(policy, selected, PhysicalSpeakers, QuadMask);
                    physicalWritten = true;
                }
                if (physicalWritten || previous.FullRange != QuadMask)
                {
                    SetMask(policy, selected, FullRangeSpeakers, QuadMask);
                    fullRangeWritten = true;
                }
                // Reopen both the property store and the audio client after Windows processes the change.
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    await Task.Delay(200, cancellationToken).ConfigureAwait(false);
                    using var endpoint = devices.GetDevice(selected);
                    using var client = endpoint.AudioClient;
                    if (IsQuad(client.MixFormat) && ReadLayout(endpoint).IsFullRangeQuad &&
                        IsQuad(ReadDeviceFormat(policy, selected, false)))
                    {
                        configured = true;
                        return;
                    }
                }
                throw new IOException(L10n.Text("无法设置四声道。请关闭使用手柄音频的游戏后重试，或打开 Windows 声音设置手动配置。"));
            }
            finally
            {
                if (!configured)
                {
                    if (formatWritten)
                        TryRestore(() => SetFormat(policy, selected, original));
                    if (physicalWritten || formatWritten)
                        TryRestore(() => SetMask(policy, selected, PhysicalSpeakers, previous.Physical));
                    if (fullRangeWritten || physicalWritten || formatWritten)
                        TryRestore(() => SetMask(policy, selected, FullRangeSpeakers, previous.FullRange));
                }
            }
        }
        finally { Marshal.FinalReleaseComObject(policyObject); }
    }

    private static SpeakerLayout ReadLayout(MMDevice endpoint)
    {
        var properties = endpoint.Properties;
        uint? Read(PropertyKey key) => !properties.Contains(key) ? null : properties[key].Value switch
        {
            uint mask => mask,
            int mask when mask >= 0 => (uint)mask,
            _ => throw new InvalidOperationException("Unexpected speaker mask type.")
        };
        return new SpeakerLayout(Read(PhysicalSpeakers), Read(FullRangeSpeakers));
    }

    private static void TryRestore(Action restore)
    {
        try { restore(); }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException
            or UnauthorizedAccessException or NotSupportedException or IOException) { }
    }

    // PROPVARIANT on x64/ARM64. VT_EMPTY removes a previously absent property during rollback.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct SpeakerValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public uint Mask;
    }

    private static void SetMask(IPolicyConfig policy, string endpointId, PropertyKey key, uint? mask)
    {
        var value = mask.HasValue
            ? new SpeakerValue { Type = (ushort)VarEnum.VT_UI4, Mask = mask.Value }
            : default;
        Marshal.ThrowExceptionForHR(policy.SetPropertyValue(endpointId, 0, ref key, ref value));
    }

    private static WaveFormat? FindSupportedFormat(AudioClient client, WaveFormat current, WaveFormat oem)
    {
        if (IsQuad(oem))
            return oem;

        foreach (int rate in new[] { current.SampleRate, oem.SampleRate, 48000 }.Distinct())
        foreach (int bits in new[] { current.BitsPerSample, oem.BitsPerSample, 16, 24 }.Where(value => value is 16 or 24).Distinct())
        {
            WaveFormat format = MakeQuadFormat(rate, bits);
            try
            {
                if (client.IsFormatSupported(AudioClientShareMode.Exclusive, format))
                    return format;
            }
            catch (COMException) { }
        }
        return null;
    }

    private static WaveFormat MakeQuadFormat(int sampleRate, int bits)
    {
        var format = new WaveFormatExtensible(sampleRate, bits, 4);
        IntPtr native = WaveFormat.MarshalToPtr(format);
        try
        {
            // WAVEFORMATEXTENSIBLE.dwChannelMask is at byte offset 20.
            // NAudio's ordinary constructor uses sequential speaker bits.
            Marshal.WriteInt32(native, 20, QuadMask);
            return WaveFormat.MarshalFromPtr(native);
        }
        finally { Marshal.FreeHGlobal(native); }
    }

    private static bool IsQuad(WaveFormat format)
    {
        if (format.Channels != 4 || format is not WaveFormatExtensible)
            return false;
        IntPtr native = WaveFormat.MarshalToPtr(format);
        try { return Marshal.ReadInt32(native, 20) == QuadMask; }
        finally { Marshal.FreeHGlobal(native); }
    }

    private static WaveFormat ReadDeviceFormat(IPolicyConfig policy, string endpointId, bool oem)
    {
        IntPtr native = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(policy.GetDeviceFormat(endpointId, oem ? 1 : 0, out native));
            if (native == IntPtr.Zero)
                throw new IOException(L10n.Text("当前音频输出格式无法用于震动。"));
            return WaveFormat.MarshalFromPtr(native);
        }
        finally { Marshal.FreeCoTaskMem(native); }
    }

    private static void SetFormat(IPolicyConfig policy, string endpointId, WaveFormat format)
    {
        IntPtr native = WaveFormat.MarshalToPtr(format);
        try { Marshal.ThrowExceptionForHR(policy.SetDeviceFormat(endpointId, native, IntPtr.Zero)); }
        finally { Marshal.FreeHGlobal(native); }
    }

    // Windows does not expose a public setter for the shared endpoint format.
    // Preserve the intervening IPolicyConfig slots before SetPropertyValue.
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig]
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string endpointId, out IntPtr format);
        [PreserveSig]
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string endpointId, int oem, out IntPtr format);
        [PreserveSig]
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string endpointId);
        [PreserveSig]
        int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string endpointId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig]
        int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string endpointId, int useDefault, IntPtr period, IntPtr minimum);
        [PreserveSig]
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string endpointId, IntPtr period);
        [PreserveSig]
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string endpointId, IntPtr mode);
        [PreserveSig]
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string endpointId, IntPtr mode);
        [PreserveSig]
        int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string endpointId, int effectsStore, ref PropertyKey key, IntPtr value);
        [PreserveSig]
        int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string endpointId, int effectsStore, ref PropertyKey key, ref SpeakerValue value);
    }
}
