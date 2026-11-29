using System.ComponentModel;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DS5Dongle.Settings;

internal sealed class VirtualControllerBridge : IDisposable
{
    public const string DriverUrl = "https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0";
    private readonly ControllerSession controller;
    private readonly ViGEmClient client;
    private readonly IVirtualGamepad target;
    private readonly byte[] dualShockReport = new byte[63];
    private byte reportCounter;
    private readonly Task? dualShockFeedback;
    public bool IsDualShock { get; }
    private readonly object gate = new();
    private readonly object rumbleGate = new();
    private int motorRequest;
    private int appliedRumble;
    private bool neutral = true;
    private volatile bool disposed;
    private volatile string? failure;
    public volatile bool MapGuide;
    public volatile bool SwapFaceButtons;

    public string? Failure => failure;

    public VirtualControllerBridge(ControllerSession controller, bool dualShock)
    {
        this.controller = controller;
        client = new ViGEmClient();
        try
        {
            IsDualShock = dualShock;
            if (dualShock)
            {
                var ds4 = client.CreateDualShock4Controller();
                target = ds4;
            }
            else
            {
                var xbox = client.CreateXbox360Controller();
                target = xbox;
                xbox.FeedbackReceived += OnFeedback;
            }
            target.AutoSubmitReport = false;
            target.Connect();
            if (target is IDualShock4Controller dualShockTarget)
                dualShockFeedback = Task.Run(() => ReadDualShockFeedback(dualShockTarget));
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public void Submit(ControllerFrame? frame)
    {
        lock (gate)
        {
            if (disposed || failure is not null || (frame is null && neutral))
                return;
            try
            {
                if (target is IDualShock4Controller dualShock)
                {
                    DualShockReport.Fill(dualShockReport, frame, ++reportCounter);
                    dualShock.SubmitRawReport(dualShockReport);
                }
                else if (target is IXbox360Controller xbox)
                {
                    if (frame is null)
                        xbox.ResetReport();
                    else
                        FillXboxReport(xbox, frame);
                    xbox.SubmitReport();
                }
                neutral = frame is null;
            }
            catch (Exception error) when (IsDriverError(error))
            {
                failure = error.Message;
            }
        }
    }

    private void FillXboxReport(IXbox360Controller target, ControllerFrame frame)
    {
        int input = frame.Buttons;
        ushort buttons = 0;
        if ((input & 0x83) != 0) buttons |= 0x0001;
        if ((input & 0x38) != 0) buttons |= 0x0002;
        if ((input & 0xE0) != 0) buttons |= 0x0004;
        if ((input & 0x0E) != 0) buttons |= 0x0008;
        if ((input & (1 << 17)) != 0) buttons |= 0x0010; // Options → Start
        if ((input & (1 << 16)) != 0) buttons |= 0x0020; // Create → Back
        if ((input & (1 << 18)) != 0) buttons |= 0x0040;
        if ((input & (1 << 19)) != 0) buttons |= 0x0080;
        if ((input & (1 << 12)) != 0) buttons |= 0x0100;
        if ((input & (1 << 13)) != 0) buttons |= 0x0200;
        if (MapGuide && (input & (1 << 20)) != 0) buttons |= 0x0400;
        bool nintendoLayout = SwapFaceButtons;
        if ((input & (1 << Shortcut.CrossButton)) != 0) buttons |= nintendoLayout ? (ushort)0x2000 : (ushort)0x1000;
        if ((input & (1 << Shortcut.CircleButton)) != 0) buttons |= nintendoLayout ? (ushort)0x1000 : (ushort)0x2000;
        if ((input & (1 << 8)) != 0) buttons |= nintendoLayout ? (ushort)0x8000 : (ushort)0x4000;
        if ((input & (1 << 11)) != 0) buttons |= nintendoLayout ? (ushort)0x4000 : (ushort)0x8000;
        target.SetButtonsFull(buttons);
        target.SetAxisValue(Xbox360Axis.LeftThumbX, Stick(frame.LeftX));
        target.SetAxisValue(Xbox360Axis.LeftThumbY, Stick(frame.LeftY, invert: true));
        target.SetAxisValue(Xbox360Axis.RightThumbX, Stick(frame.RightX));
        target.SetAxisValue(Xbox360Axis.RightThumbY, Stick(frame.RightY, invert: true));
        target.SetSliderValue(Xbox360Slider.LeftTrigger, frame.LeftTrigger);
        target.SetSliderValue(Xbox360Slider.RightTrigger, frame.RightTrigger);
    }

    private static short Stick(byte value, bool invert = false)
    {
        int delta = value - 128;
        int scaled = delta < 0 ? delta * 256 : delta * 32767 / 127;
        return (short)(invert ? Math.Min(short.MaxValue, -scaled) : scaled);
    }

    private void OnFeedback(object sender, Xbox360FeedbackReceivedEventArgs args) =>
        Volatile.Write(ref motorRequest, args.LargeMotor | (args.SmallMotor << 8));

    private void ReadDualShockFeedback(IDualShock4Controller target)
    {
        try
        {
            while (!disposed)
            {
                var data = target.AwaitRawOutputReport(100, out bool timeout);
                if (!timeout && DualShockReport.ReadVibration(data) is int vibration)
                    Volatile.Write(ref motorRequest, vibration);
            }
        }
        catch (Exception error) when (IsDriverError(error))
        {
            if (!disposed)
                failure = error.Message;
        }
    }

    public bool HasRumbleChange(bool enabled) => Volatile.Read(ref appliedRumble) != (enabled ? Volatile.Read(ref motorRequest) : 0);

    public void SyncRumble(bool enabled)
    {
        if (!controller.HasOutput)
            return;
        lock (rumbleGate)
        {
            if (disposed)
                return;
            int requested = enabled ? Volatile.Read(ref motorRequest) : 0;
            if (requested == appliedRumble)
                return;
            controller.SetCompatibleVibration((byte)requested, (byte)(requested >> 8));
            Volatile.Write(ref appliedRumble, requested);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            dualShockFeedback?.GetAwaiter().GetResult();
            lock (rumbleGate)
            {
                try
                {
                    if (appliedRumble != 0)
                        controller.SetCompatibleVibration(0, 0);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException) { }
            }
            if (target is IXbox360Controller xbox)
                xbox.FeedbackReceived -= OnFeedback;
            try { target.Disconnect(); }
            catch (Exception error) when (IsDriverError(error)) { }
            finally
            {
                (target as IDisposable)?.Dispose();
                client.Dispose();
            }
        }
    }

    public static bool IsDriverError(Exception error) =>
        error is Win32Exception or DllNotFoundException or BadImageFormatException or TypeInitializationException
        || error.GetType().Namespace?.StartsWith("Nefarius.ViGEm.Client", StringComparison.Ordinal) == true;
}
