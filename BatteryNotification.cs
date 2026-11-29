using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace DS5Dongle.Settings;

internal sealed class BatteryNotification
{
    private readonly DispatcherTimer dismiss = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly Queue<(BatteryEvent Kind, string Controller, int? Percent, bool PlaySound)> pending = new();
    private nint window;

    public BatteryNotification()
    {
        dismiss.Tick += (_, _) =>
        {
            if (pending.TryDequeue(out var next))
                DisplayPopup(next.Kind, next.Controller, next.Percent, next.PlaySound);
            else
                HidePopup();
        };
    }

    public void ShowPopup(BatteryEvent kind, string controller, int? percent, bool playSound)
    {
        if (kind == BatteryEvent.Disconnected)
            pending.Clear();
        else if (dismiss.IsEnabled)
        {
            if (pending.Count < 4)
                pending.Enqueue((kind, controller, percent, playSound));
            return;
        }
        DisplayPopup(kind, controller, percent, playSound);
    }

    private void DisplayPopup(BatteryEvent kind, string controller, int? percent, bool playSound)
    {
        string title = L10n.Text(kind switch
        {
            BatteryEvent.ChargerConnected => "DualSense控制器已连接交流电",
            BatteryEvent.ChargerDisconnected => "DualSense控制器已断开交流电",
            BatteryEvent.Disconnected => "DualSense控制器已断开连接",
            _ => "手柄电量低"
        });

        // The native window has no chrome. The bitmap's alpha channel defines its entire visible shape.
        if (window == 0)
        {
            const uint transparentLayer = 0x080800A8; // No activate, layered, tool window, click-through, topmost.
            const uint popupStyle = 0x80000000;
            window = CreateWindowExW(transparentLayer, "STATIC", "DualSense Assistant", popupStyle,
                0, 0, 0, 0, 0, 0, 0, 0);
        }

        if (window == 0 || !DrawPopup(kind, title, controller, percent))
        {
            HidePopup();
            return;
        }
        ShowWindow(window, 4); // SW_SHOWNOACTIVATE
        dismiss.Stop();
        dismiss.Start();
        if (playSound)
            PlaySoundW("SystemAsterisk", 0, 0x00010003); // Alias, asynchronous, no fallback sound.
    }

    private unsafe bool DrawPopup(BatteryEvent kind, string title, string controller, int? percent)
    {
        nint foreground = GetForegroundWindow();
        var display = foreground == 0 ? DisplayArea.Primary
            : DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(foreground), DisplayAreaFallback.Primary);
        RectInt32 area = display.WorkArea;
        float dpiScale = foreground == 0 ? 1f : Math.Max(GetDpiForWindow(foreground), 96u) / 96f;
        float scale = Math.Min(dpiScale, Math.Min(area.Width / (float)BatteryPopupArtwork.Width,
            area.Height / (float)BatteryPopupArtwork.Height));
        if (scale <= 0)
            return false;
        int width = (int)Math.Ceiling(BatteryPopupArtwork.Width * scale);
        int height = (int)Math.Ceiling(BatteryPopupArtwork.Height * scale);
        int gap = (int)(18 * scale);
        var position = new NativePoint(Math.Max(area.X, area.X + area.Width - width - gap),
            area.Y + Math.Min(gap, Math.Max(0, area.Height - height)));
        var size = new NativePoint(width, height);

        var header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader), Width = width, Height = -height, Planes = 1, BitCount = 32
        };
        nint pixels = CreateDIBSection(0, in header, 0, out nint bits, 0, 0);
        if (pixels == 0)
            return false;
        nint dc = CreateCompatibleDC(0);
        try
        {
            if (dc == 0)
                return false;
            new Span<byte>((void*)bits, checked(width * height * sizeof(uint))).Clear();
            using (var bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits))
            using (var graphics = Graphics.FromImage(bitmap))
                BatteryPopupArtwork.Draw(graphics, scale, kind, title, controller, percent);

            nint previous = SelectObject(dc, pixels);
            if (previous == 0 || previous == -1)
                return false;
            try
            {
                var origin = new NativePoint(0, 0);
                var blend = new BlendFunction { Opacity = 255, AlphaFormat = 1 };
                return UpdateLayeredWindow(window, 0, in position, in size, dc, in origin, 0, in blend, 2);
            }
            finally { SelectObject(dc, previous); }
        }
        catch (ExternalException) { return false; }
        finally
        {
            if (dc != 0)
                DeleteDC(dc);
            DeleteObject(pixels);
        }
    }

    public void HidePopup()
    {
        dismiss.Stop();
        pending.Clear();
        if (window != 0)
            ShowWindow(window, 0);
    }

    public void Close()
    {
        HidePopup();
        if (window != 0)
        {
            DestroyWindow(window);
            window = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPixelsPerMeter, YPixelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte Operation, Flags, Opacity, AlphaFormat;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint extendedStyle, string windowClass, string caption, uint style,
        int x, int y, int width, int height, nint owner, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint window, nint screen, in NativePoint position,
        in NativePoint size, nint source, in NativePoint origin, uint colorKey, in BlendFunction blend, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapInfoHeader info, uint palette,
        out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint handle);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool PlaySoundW(string alias, nint module, uint flags);
}
