namespace DS5Dongle.Settings;

internal enum CaptureProvider { XboxGameBar, Nvidia }
internal enum CaptureAction { Screenshot, ToggleRecording }

internal sealed class PsCaptureGesture(CaptureProvider provider)
{
    private const int RecordingMinMs = 600;
    private const int RecordingMaxMs = 3000;
    private bool armed;
    private long? pressedAt;
    private long? lastReportAt;

    public CaptureProvider Provider { get; } = provider;

    // Process full-rate HID reports so a fast tap still counts between UI timer ticks.
    public CaptureAction? Read(ControllerFrame frame)
    {
        long now = frame.ReceivedAt;
        if (lastReportAt is long previous && now - previous > RecordingMaxMs)
            Reset();
        lastReportAt = now;

        if ((frame.Buttons & Shortcut.PsMask) != 0)
        {
            if (armed)
                pressedAt ??= now;
            return null;
        }

        // Decide only on release. Longer holds are reserved for controller power-off.
        armed = true;
        if (pressedAt is not long down)
            return null;

        pressedAt = null;
        return (now - down) switch
        {
            < RecordingMinMs => CaptureAction.Screenshot,
            <= RecordingMaxMs => CaptureAction.ToggleRecording,
            _ => null
        };
    }

    public void Reset()
    {
        armed = false;
        pressedAt = null;
        lastReportAt = null;
    }
}
