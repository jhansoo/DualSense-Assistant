using System.Text.Json;

namespace DS5Dongle.Settings;

internal sealed record BatteryOptions(bool LowPopup = false, bool ChargingPopup = false, bool Sound = false,
    bool Blink = false, int Threshold = 20, bool PlayerLights = false, bool DisconnectPopup = false,
    bool WindowsNotifications = false);

internal enum LightbarEffect { Solid, Breathe, Blink, Neon, Off }
internal sealed record LightbarOptions(bool Enabled = false, LightbarEffect Effect = LightbarEffect.Solid,
    string Color = "489CFF", int CycleMilliseconds = 2400);

internal sealed class AppPreferences
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DS5Dongle.Settings");
    private static readonly string FilePath = Path.Combine(Folder, "preferences.json");

    public string Language { get; set; } = "zh-Hans";
    public int Theme { get; set; }
    public string? Accent { get; set; }
    public bool Acrylic { get; set; }
    public bool ControllerNavigation { get; set; } = true;
    public bool KeepRunningAfterClose { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public bool AutoDownloadAppUpdates { get; set; } = true;
    public bool MouseEnabled { get; set; }
    public int MouseSensitivity { get; set; } = 35;
    public bool XboxEnabled { get; set; }
    public bool DualShockEnabled { get; set; }
    public bool XboxVibration { get; set; } = true;
    public bool GameBarEnabled { get; set; }
    public bool PsCaptureEnabled { get; set; }
    public CaptureProvider PsCaptureProvider { get; set; } = CaptureProvider.XboxGameBar;
    public bool KeepTriggerPlaying { get; set; }
    public bool AudioVibrationEnabled { get; set; }
    public int AudioVibrationStrength { get; set; } = 50;
    public bool SwapXboxFaceButtons { get; set; }
    public string? NotifiedRelease { get; set; }
    public BatteryOptions Battery { get; set; } = new();
    public LightbarOptions Lightbar { get; set; } = new();

    public static AppPreferences Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(FilePath)) ?? new();
            settings.Battery ??= new();
            settings.Battery = settings.Battery with { Threshold = Math.Clamp(settings.Battery.Threshold, 1, 100) };
            settings.Lightbar ??= new();
            settings.Lightbar = settings.Lightbar with
            {
                Effect = Enum.IsDefined(settings.Lightbar.Effect) ? settings.Lightbar.Effect : LightbarEffect.Solid,
                CycleMilliseconds = Math.Clamp(settings.Lightbar.CycleMilliseconds, 500, 10000)
            };
            settings.Theme = Math.Clamp(settings.Theme, 0, 2);
            settings.MouseSensitivity = Math.Clamp(settings.MouseSensitivity, 10, 100);
            if (!Enum.IsDefined(settings.PsCaptureProvider))
                settings.PsCaptureProvider = CaptureProvider.XboxGameBar;
            settings.AudioVibrationStrength = Math.Clamp(settings.AudioVibrationStrength, 1, 100);
            return settings;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
