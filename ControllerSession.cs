using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace DS5Dongle.Settings;

internal sealed class ControllerSession(HidInterface device, DongleSession? dongle, bool hasExtendedInput = true)
{
    public HidInterface Device { get; } = device;
    public DongleSession? Dongle { get; } = dongle;
    public ConnectionKind Kind => Dongle is not null ? ConnectionKind.Dongle
        : Device.IsBluetooth ? ConnectionKind.Bluetooth : ConnectionKind.Usb;
    public bool HasOutput => Device.OutputLength >= (Device.IsBluetooth ? 78 : 48);
    public bool HasExtendedInput { get; } = hasExtendedInput;
    public bool CanPowerOff => Device.IsBluetooth && Device.BluetoothAddress != 0;
    public Rgb DefaultLightbar => Dongle?.Layout.HasButtonTables == true ? new(255, 215, 0) : new(0, 0, 255);
    private readonly object outputLock = new();
    private byte bluetoothSequence;
    private (byte Large, byte Small) audioVibration, xboxVibration, sentVibration;
    private bool previewOwnsVibration;
    private volatile bool gameOwnsVibration;
    private volatile bool audioHapticsActive;
    public bool AudioHapticsReady => audioHapticsActive && !gameOwnsVibration && !Volatile.Read(ref previewOwnsVibration);

    public static ControllerSession Connect(HidInterface device, ConnectionKind kind)
    {
        if (kind == ConnectionKind.Dongle)
            return new ControllerSession(device, DongleSession.Connect(device));

        using var hid = new WindowsHid(device, readOnly: true);
        if (kind == ConnectionKind.Bluetooth)
        {
            // Reading the calibration feature asks the controller for full input reports.
            try { _ = hid.GetFeature(0x05, 500); }
            catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
        }
        long deadline = Environment.TickCount64 + 900;
        ControllerFrame? frame = null;
        do
        {
            try
            {
                byte[] sample = hid.ReadInput(TimeSpan.FromMilliseconds(300));
                frame = ControllerFrame.Parse(sample, device.IsBluetooth) ?? frame;
            }
            catch (TimeoutException) { }
        } while (frame?.HasMotion != true && Environment.TickCount64 < deadline);
        if (frame is null)
            throw new InvalidDataException(L10n.Text("设备没有返回可识别的 DualSense 输入。"));
        return new ControllerSession(device, null, frame.HasMotion);
    }

    public void SetLights(Rgb? color, byte? playerLights, bool verify)
    {
        using var hid = OpenOutput(verify);
        byte[] report = CreateOutputReport();
        if (color is Rgb rgb)
        {
            report[2] |= 0x04;
            report[45] = rgb.Red;
            report[46] = rgb.Green;
            report[47] = rgb.Blue;
        }
        if (playerLights is byte lights)
        {
            report[2] |= 0x10;
            report[44] = lights;
        }
        WriteOutput(hid, report);
    }

    public void SetCompatibleVibration(byte large, byte small, bool fromAudio = false)
    {
        lock (outputLock)
        {
            if (fromAudio)
                audioVibration = (large, small);
            else
            {
                xboxVibration = (large, small);
                gameOwnsVibration = xboxVibration != default;
            }
            if (!previewOwnsVibration)
                SendCompatibleVibration(xboxVibration != default ? xboxVibration : audioVibration);
        }
    }

    private void SendCompatibleVibration((byte Large, byte Small) vibration)
    {
        if (sentVibration == vibration)
            return;
        using var hid = OpenOutput(verify: false);
        byte[] report = CreateOutputReport();
        report[1] = 0x03;
        report[3] = vibration.Small;
        report[4] = vibration.Large;
        WriteOutput(hid, report);
        sentVibration = vibration;
        audioHapticsActive = false;
    }

    public void PrepareAudioHaptics()
    {
        lock (outputLock)
        {
            if (audioHapticsActive || gameOwnsVibration || previewOwnsVibration)
                return;
            using var hid = OpenOutput(verify: false);
            byte[] report = CreateOutputReport();
            report[1] = 0x02; // Select the audio haptics path and clear compatible mode.
            WriteOutput(hid, report);
            audioHapticsActive = true;
        }
    }

    public void ReleaseAudioHaptics()
    {
        lock (outputLock)
            audioHapticsActive = false;
    }

    public async Task PlayHapticPreviewAsync(HapticPreview preview, nint ownerWindow, bool keepPlaying, CancellationToken stop)
    {
        byte[] startReport = CreateOutputReport();
        byte[] stopReport = CreateOutputReport();
        preview.FillOutput(startReport, playing: true);
        preview.FillOutput(stopReport, playing: false);
        using var hid = OpenOutput(verify: true);
        bool audioDemo = preview.Kind == PreviewKind.DualSenseAudio;
        bool sustained = !audioDemo && preview.Kind != PreviewKind.Rumble;
        if (stop.IsCancellationRequested || (audioDemo || sustained && !keepPlaying) && GetForegroundWindow() != ownerWindow)
            return;
        try
        {
            lock (outputLock)
            {
                previewOwnsVibration = true;
                audioHapticsActive = false;
                SendCompatibleVibration(default);
                WriteOutput(hid, startReport);
            }
            if (audioDemo)
                await HapticAudio.PlayDemoAsync(this, stop).ConfigureAwait(false);
            else if (sustained && keepPlaying)
                await Task.Delay(Timeout.InfiniteTimeSpan, stop).ConfigureAwait(false);
            else if (sustained)
            {
                while (GetForegroundWindow() == ownerWindow)
                    await Task.Delay(60, stop).ConfigureAwait(false);
            }
            else
                await Task.Delay(preview.Duration, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            lock (outputLock)
            {
                try { WriteOutput(hid, stopReport); }
                finally { previewOwnsVibration = false; }
                SendCompatibleVibration(xboxVibration != default ? xboxVibration : audioVibration);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    private WindowsHid OpenOutput(bool verify) => verify && Dongle is DongleSession bridge ? bridge.OpenVerified() : new WindowsHid(Device);

    private byte[] CreateOutputReport()
    {
        if (!HasOutput)
            throw new IOException(L10n.Text("此设备没有兼容的手柄输出接口。"));
        var report = new byte[Device.IsBluetooth ? 48 : Device.OutputLength];
        report[0] = 0x02;
        return report;
    }

    private void WriteOutput(WindowsHid hid, byte[] usbReport)
    {
        lock (outputLock)
        {
            if (!Device.IsBluetooth)
            {
                hid.WriteOutput(usbReport);
                return;
            }

            // Bluetooth adds a sequence/tag and a CRC seeded with the HID output header.
            var report = new byte[Device.OutputLength];
            report[0] = 0x31;
            report[1] = (byte)((bluetoothSequence++ & 0x0F) << 4);
            report[2] = 0x10;
            usbReport.AsSpan(1, 47).CopyTo(report.AsSpan(3));
            uint crc = AppendCrc(uint.MaxValue, 0xA2);
            foreach (byte value in report.AsSpan(0, 74))
                crc = AppendCrc(crc, value);
            BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(74), ~crc);
            hid.WriteOutput(report);
        }
    }

    private static uint AppendCrc(uint crc, byte value)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        return crc;
    }
}
