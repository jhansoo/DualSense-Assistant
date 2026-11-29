using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DS5Dongle.Settings;

internal sealed record UpstreamRelease(string Tag, Version Version)
{
    public string Url => $"{Upstream.Repository}/releases/tag/{Uri.EscapeDataString(Tag)}";
}

internal static class Upstream
{
    public const string Repository = "https://github.com/awalol/DS5Dongle";
    public const string WebApp = "https://ds5.awalol.eu.org/";
    public const string WebSource = "https://github.com/awalol/ds5dongle-config-web/tree/4474e6f7e1d5c6a3886aaf81ddafa21ee2d2a398";
    public const string FirmwareSource = Repository + "/tree/f00b2f738548f6a48a894282eca1c9588cd43907";
    public const string License = Repository + "/blob/f00b2f738548f6a48a894282eca1c9588cd43907/LICENSE";
    public const string AppName = "DualSense Assistant";
    public static string AppVersion { get; } = typeof(Upstream).Assembly.GetName().Version!.ToString(3);
    public static Version Baseline { get; } = new(0, 8, 0);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static Version? ParseVersion(string? tag)
    {
        if (tag is null)
            return null;
        var match = Regex.Match(tag, @"\Av?(\d+\.\d+\.\d+)(?:-hotfix\.?([0-9]*))?\z", RegexOptions.IgnoreCase);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out Version? version))
            return null;
        if (match.Groups[2].Success)
        {
            int revision = int.TryParse(match.Groups[2].Value, out int number) ? Math.Max(1, number) : 1;
            return new Version(version.Major, version.Minor, version.Build, revision);
        }
        return version;
    }

    public static async Task<UpstreamRelease> LatestAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/awalol/DS5Dongle/releases/latest");
        request.Headers.UserAgent.ParseAdd($"DualSense-Assistant/{AppVersion}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        string? tag = document.RootElement.TryGetProperty("tag_name", out var property) ? property.GetString() : null;
        if (ParseVersion(tag) is not Version version)
            throw new InvalidDataException();
        return new UpstreamRelease(tag!, version);
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    public static bool OpenChromium()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] programDirectories =
        [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        (string Exe, string Path)[] browsers =
        [
            ("chrome.exe", @"Google\Chrome\Application\chrome.exe"),
            ("msedge.exe", @"Microsoft\Edge\Application\msedge.exe"),
            ("brave.exe", @"BraveSoftware\Brave-Browser\Application\brave.exe"),
            ("vivaldi.exe", @"Vivaldi\Application\vivaldi.exe"),
            ("opera.exe", @"Programs\Opera\opera.exe"),
            ("chromium.exe", @"Chromium\Application\chromium.exe")
        ];
        foreach (var browser in browsers)
        {
            var candidates = new List<string?>();
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{browser.Exe}");
                candidates.Add((key?.GetValue(null) as string)?.Trim('"'));
            }
            candidates.AddRange(programDirectories.Append(local).Where(directory => !string.IsNullOrEmpty(directory))
                .Select(directory => Path.Combine(directory, browser.Path)));
            foreach (string? path in candidates)
            {
                if (path is null || !Path.IsPathFullyQualified(path) ||
                    !Path.GetFileName(path).Equals(browser.Exe, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                    continue;
                try
                {
                    var command = new ProcessStartInfo(path) { UseShellExecute = false };
                    command.ArgumentList.Add(WebApp);
                    using var launched = Process.Start(command);
                    if (launched is not null)
                        return true;
                }
                catch (Win32Exception) { }
            }
        }
        return false;
    }
}
