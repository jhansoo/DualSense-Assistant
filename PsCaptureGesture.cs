namespace DS5Dongle.Settings;

internal enum CaptureProvider { XboxGameBar, Nvidia }
internal enum CaptureAction { Screenshot, ToggleRecording }

internal sealed class PsCaptureGesture(CaptureProvider provider)
{
    private const int HoldMilliseconds = 600;
    private const int InputTimeoutMilliseconds = 1500;
    private bool armed;
    private long? pressedAt;
    private long? lastReportAt;

    public CaptureProvider Provider { get; } = provider;

    // Process full-rate HID reports so a fast tap still counts between UI timer ticks.
    public CaptureAction? Read(ControllerFrame frame)
    {
        long now = frame.ReceivedAt;
        if (lastReportAt is long previous && now - previous > InputTimeoutMilliseconds)
            Reset();
        lastReportAt = now;

        if ((frame.Buttons & Shortcut.PsMask) == 0)
        {
            long? start = pressedAt;
            pressedAt = null;
            armed = true;
            if (start is long down)
                return now - down < HoldMilliseconds ? CaptureAction.Screenshot : CaptureAction.ToggleRecording;
            return null;
        }

        if (!armed)
            return null;
        pressedAt ??= now;
        if (now - pressedAt.Value < HoldMilliseconds)
            return null;

        // Fire once per hold. Releasing after a recording gesture must not take a screenshot.
        pressedAt = null;
        armed = false;
        return CaptureAction.ToggleRecording;
    }

    public void Reset()
    {
        armed = false;
        pressedAt = null;
        lastReportAt = null;
    }
}
