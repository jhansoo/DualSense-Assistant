using System.Runtime.InteropServices;

namespace DS5Dongle.Settings;

internal sealed class TouchpadMouse
{
    private const int Pad = 1 << 21;
    private const uint Move = 0x0001;
    private const uint LeftDown = 0x0002;
    private const uint RightDown = 0x0008;
    private int previousButtons;
    private bool initialized;
    private uint mouseDown;
    private TouchContact? previousTouch;
    private double carryX, carryY;

    public bool Active { get; private set; }

    public void Read(ControllerFrame? frame, int presses, double sensitivity, bool allowPsToggle)
    {
        if (frame is null)
        {
            ReleaseInput();
            return;
        }
        if (!initialized)
        {
            previousButtons = frame.Buttons;
            initialized = true;
            return;
        }

        int rising = (frame.Buttons | presses) & ~previousButtons;
        previousButtons = frame.Buttons;
        if (allowPsToggle && (rising & Shortcut.PsMask) != 0)
        {
            Active = !Active;
            ReleasePointer();
            // Wait for the next intentional press if the touchpad was held when toggling.
            return;
        }
        if (!Active)
            return;

        var first = frame.Finger1;
        var second = frame.Finger2;
        TouchContact? contact = previousTouch is TouchContact old && second?.Id == old.Id ? second : first ?? second;
        if (contact is TouchContact point && previousTouch is TouchContact before && point.Id == before.Id)
        {
            carryX += Math.Clamp(point.X - before.X, -400, 400) * sensitivity;
            carryY += Math.Clamp(point.Y - before.Y, -400, 400) * sensitivity;
            int x = (int)carryX, y = (int)carryY;
            if (x != 0 || y != 0)
            {
                Send(Move, x, y);
                carryX -= x;
                carryY -= y;
            }
        }
        else
            carryX = carryY = 0;
        previousTouch = contact;

        if ((rising & Pad) != 0 && mouseDown == 0 && contact.HasValue)
        {
            uint down = first.HasValue && second.HasValue ? RightDown : LeftDown;
            if (Send(down))
                mouseDown = down;
        }
        if ((frame.Buttons & Pad) == 0)
            ReleaseButton();
    }

    public void Stop()
    {
        Active = false;
        ReleaseInput();
    }

    private void ReleaseInput()
    {
        initialized = false;
        previousButtons = 0;
        ReleasePointer();
    }

    private void ReleasePointer()
    {
        ReleaseButton();
        previousTouch = null;
        carryX = carryY = 0;
    }

    private void ReleaseButton()
    {
        if (mouseDown != 0 && Send(mouseDown << 1))
            mouseDown = 0;
    }

    private static bool Send(uint flags, int x = 0, int y = 0)
    {
        var input = new Input { Mouse = new MouseInput { Dx = x, Dy = y, Flags = flags } };
        return SendInput(1, ref input, Marshal.SizeOf<Input>()) == 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy;
        public uint Data, Flags, Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, ref Input input, int size);
}
