using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace DS5Dongle.Settings;

internal sealed record AppRelease(string Tag, Version Version, AppInstallerAsset? Installer)
{
    public string Url => $"https://github.com/{AppUpdates.Repository}/releases/tag/{Uri.EscapeDataString(Tag)}";
}

internal sealed record AppInstallerAsset(string Name, Uri Url, string Sha256, long Size);

internal static class AppUpdates
{
    internal const string Repository = "jhansoo/DualSense-Assistant";
    private const long MaxInstallerSize = 256L * 1024 * 1024;
    private const string LauncherName = "DualSense Assistant.exe";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    public static Version CurrentVersion { get; } = Version.Parse(Upstream.AppVersion);

    public static async Task<AppRelease?> LatestAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd($"DualSense-Assistant/{CurrentVersion}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Client.SendAsync(request, deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: deadline.Token).ConfigureAwait(false);
        JsonElement release = document.RootElement;
        string? tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            Upstream.ParseVersion(tag) is not Version version || version.Revision >= 0 || version <= CurrentVersion)
            return null;

        AppInstallerAsset? installer = null;
        // The installer builder currently produces x64 packages.
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            string name = $"DualSense.Assistant_{tag!.TrimStart('v', 'V')}-Setup.exe";
            var url = new Uri($"https://github.com/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{name}");
            foreach (JsonElement asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != name || asset.GetProperty("state").GetString() != "uploaded" ||
                    asset.GetProperty("browser_download_url").GetString() != url.AbsoluteUri ||
                    !asset.TryGetProperty("digest", out var digestValue) || digestValue.GetString() is not string digest ||
                    !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 ||
                    !digest.Skip(7).All(Uri.IsHexDigit) ||
                    !asset.GetProperty("size").TryGetInt64(out long size) || size is <= 0 or > MaxInstallerSize)
                    continue;

                installer = new(name, url, digest[7..].ToUpperInvariant(), size);
                break;
            }
        }
        return new(tag!, version, installer);
    }

    public static async Task<string> DownloadAsync(AppInstallerAsset asset, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        var token = deadline.Token;
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DS5Dongle.Settings", "Updates");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, asset.Name);
        string pending = Path.Combine(directory, $"{Guid.NewGuid():N}.download");
        try
        {
            if (File.Exists(path) && await MatchesAsync(path, asset, token).ConfigureAwait(false))
                return path;

            using var response = await GetInstallerAsync(asset.Url, token).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength is long length && length != asset.Size)
                throw new InvalidDataException("Unexpected installer size.");
            using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous))
            {
                long received = 0;
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    if ((received += read) > asset.Size)
                        throw new InvalidDataException("Unexpected installer size.");
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                }
            }

            if (!await MatchesAsync(pending, asset, token).ConfigureAwait(false))
                throw new InvalidDataException("Installer SHA-256 or size does not match GitHub.");

            // Preserve Windows' normal trust prompts for this Internet download.
            File.WriteAllText(pending + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            token.ThrowIfCancellationRequested();
            File.Move(pending, path, overwrite: true);
            return path;
        }
        finally
        {
            try { File.Delete(pending); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<bool> MatchesAsync(string path, AppInstallerAsset asset, CancellationToken token)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous);
        return input.Length == asset.Size &&
            Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false)) == asset.Sha256;
    }

    private static async Task<HttpResponseMessage> GetInstallerAsync(Uri url, CancellationToken token)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length > 0 ||
                url.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                break;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd($"DualSense-Assistant/{CurrentVersion}");
            var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
                return response;
            using (response)
            {
                if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                    HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) ||
                    response.Headers.Location is not Uri location)
                    throw new HttpRequestException("Installer download failed.", null, response.StatusCode);
                url = new Uri(url, location);
            }
        }
        throw new InvalidDataException("Unexpected installer download location.");
    }

    public static string? InstalledLauncher()
    {
        string identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Upstream.AppName.ToUpperInvariant())))[..20];
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DSA-{identity}");
        if (key?.GetValue("InstallLocation") is not string root || !Path.IsPathFullyQualified(root) ||
            !File.Exists(Path.Combine(root, "_DSA_Install.ini")) ||
            !string.Equals(Path.Combine(root, "app", LauncherName), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            return null;
        string launcher = Path.Combine(root, LauncherName);
        return File.Exists(launcher) ? launcher : null;
    }

    public static void LaunchAfterExit(string launcher, string installer, AppInstallerAsset asset)
    {
        string directory = Path.GetDirectoryName(installer)!;
        string helper = Path.Combine(directory, "ApplyUpdate.exe");
        File.Copy(launcher, helper, overwrite: true);
        var command = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = directory };
        command.ArgumentList.Add("--apply-update");
        command.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        command.ArgumentList.Add(asset.Name);
        command.ArgumentList.Add(asset.Sha256);
        // The standalone helper has no access to the app's translation resources after exit.
        command.ArgumentList.Add(L10n.Text("正在退出应用…"));
        command.ArgumentList.Add(L10n.Text("正在校验安装包…"));
        command.ArgumentList.Add(L10n.Text("正在安装更新…"));
        command.ArgumentList.Add(L10n.Text("正在重新启动应用…"));
        using var process = Process.Start(command) ?? throw new IOException("Could not start the update helper.");
    }
}
