using System.Runtime.InteropServices;

namespace DS5Dongle.Settings;

internal sealed class TrayIcon(nint owner, string title, string openLabel, string exitLabel) : IDisposable
{
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private const uint CallbackMessage = 0x800A;
    private const uint ContextMenu = 0x007B, DestroyWindow = 0x0082;
    private const uint LeftButtonUp = 0x0202, Select = 0x0400, KeySelect = 0x0401, BalloonClick = 0x0405;
    private const uint MessageFlag = 1, IconFlag = 2, TipFlag = 4, InfoFlag = 0x10, ShowTipFlag = 0x80;
    private const uint InfoIcon = 1, NoSound = 0x10;
    private const uint OpenCommand = 1, ExitCommand = 2;
    private const uint MenuRightButton = 2, MenuReturnCommand = 0x0100;
    private const uint LoadFromFile = 0x0010, DefaultIconSize = 0x0040;
    private const nuint SubclassId = 1;

    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private SubclassCallback? callback;
    private nint icon;
    private bool ownsIcon;
    private bool added;

    public event Action? OpenRequested;
    public event Action? ExitRequested;

    public bool TryShow()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico");
        icon = LoadImage(0, path, 1, 0, 0, LoadFromFile | DefaultIconSize);
        ownsIcon = icon != 0;
        if (!ownsIcon)
            icon = LoadIcon(0, 32512);
        if (owner == 0 || icon == 0)
            return false;

        SubclassCallback handler = OnWindowMessage;
        if (!SetWindowSubclass(owner, handler, SubclassId, 0))
            return false;
        callback = handler;
        return RegisterIcon();
    }

    public void Notify(string heading, string message)
    {
        if (!added)
            return;
        var data = CreateData();
        data.Flags = InfoFlag;
        data.InfoTitle = heading;
        data.Info = message;
        data.InfoFlags = InfoIcon | NoSound;
        ShellNotifyIcon(Modify, ref data);
    }

    private bool RegisterIcon()
    {
        var data = CreateData();
        data.Flags = MessageFlag | IconFlag | TipFlag | ShowTipFlag;
        data.CallbackMessage = CallbackMessage;
        data.Icon = icon;
        data.Tip = title;
        added = ShellNotifyIcon(Add, ref data);
        if (!added)
            return false;

        data.Version = 4;
        if (ShellNotifyIcon(SetVersion, ref data))
            return true;
        RemoveIcon();
        return false;
    }

    private NotifyIconData CreateData() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = owner,
        Id = 1,
        Tip = "",
        Info = "",
        InfoTitle = ""
    };

    private nint OnWindowMessage(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == CallbackMessage)
        {
            switch (unchecked((uint)lParam) & 0xffffu)
            {
                case Select or KeySelect or LeftButtonUp or BalloonClick:
                    OpenRequested?.Invoke();
                    break;
                case ContextMenu:
                    ShowMenu(unchecked((short)wParam), unchecked((short)(wParam >> 16)));
                    break;
            }
            return 0;
        }

        if (taskbarCreated != 0 && message == taskbarCreated)
        {
            if (!RegisterIcon())
                OpenRequested?.Invoke();
        }
        else if (message == DestroyWindow)
            Dispose();
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void ShowMenu(int x, int y)
    {
        nint menu = CreatePopupMenu();
        if (menu == 0)
            return;
        try
        {
            AppendMenu(menu, 0, OpenCommand, openLabel);
            AppendMenu(menu, 0, ExitCommand, exitLabel);
            SetForegroundWindow(owner);
            uint command = TrackPopupMenu(menu, MenuReturnCommand | MenuRightButton, x, y, 0, owner, 0);
            PostMessage(owner, 0, 0, 0);
            if (command == OpenCommand)
                OpenRequested?.Invoke();
            else if (command == ExitCommand)
                ExitRequested?.Invoke();
        }
        finally { DestroyMenu(menu); }
    }

    private void RemoveIcon()
    {
        if (!added)
            return;
        var data = CreateData();
        ShellNotifyIcon(Delete, ref data);
        added = false;
    }

    public void Dispose()
    {
        RemoveIcon();
        if (callback is SubclassCallback handler)
        {
            RemoveWindowSubclass(owner, handler, SubclassId);
            callback = null;
        }
        if (ownsIcon)
            DestroyIcon(icon);
        icon = 0;
        ownsIcon = false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassCallback(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint window, SubclassCallback callback, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint window, SubclassCallback callback, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string text);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint bounds);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nuint wParam, nint lParam);
}
