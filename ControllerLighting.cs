using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace DS5Dongle.Settings;

internal readonly record struct Rgb(byte Red, byte Green, byte Blue)
{
    public static Rgb Parse(string? text)
    {
        if (text is { Length: 6 } && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
            return new((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return new(72, 156, 255);
    }

    public Rgb AtIntensity(double amount) => new((byte)Math.Round(Red * amount),
        (byte)Math.Round(Green * amount), (byte)Math.Round(Blue * amount));

    public static Rgb Rainbow(double phase)
    {
        double position = phase * 6;
        int segment = (int)position;
        byte rise = (byte)Math.Round(255 * (position - segment));
        byte fall = (byte)(255 - rise);
        return segment switch
        {
            0 => new(255, rise, 0), 1 => new(fall, 255, 0), 2 => new(0, 255, rise),
            3 => new(0, fall, 255), 4 => new(rise, 0, 255), _ => new(255, 0, fall)
        };
    }
}

internal sealed class ForegroundGame
{
    private uint lastProcess;
    private bool knownGame;

    public bool IsActive()
    {
        nint foreground = GetForegroundWindow();
        if (foreground == 0)
            return false;
        GetWindowThreadProcessId(foreground, out uint process);
        if (process == Environment.ProcessId)
            return false;
        if (SHQueryUserNotificationState(out int state) == 0 && state is 1 or 2 or 3 or 4)
            return true;
        if (process == lastProcess)
            return knownGame;

        lastProcess = process;
        knownGame = false;
        try
        {
            using var target = Process.GetProcessById((int)process);
            string? executable = target.MainModule?.FileName;
            knownGame = executable?.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) == true
                || executable?.Contains(@"\XboxGames\", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception error) when (error is ArgumentException or Win32Exception or InvalidOperationException) { }
        return knownGame;
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
