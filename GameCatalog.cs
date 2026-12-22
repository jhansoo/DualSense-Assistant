using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace DS5Dongle.Settings;

internal sealed record InstalledGame(string Name, string Platform, string Target, string? Artwork = null, string[]? Arguments = null,
    string? FallbackArtwork = null, uint? CoverAppId = null)
{
    public bool SupportsForzaHorizonEnhanced
    {
        get
        {
            if (Target is "steam://rungameid/1293830" or "steam://rungameid/1551360" or "steam://rungameid/2483190")
                return true;
            if (Target.StartsWith(@"shell:AppsFolder\Microsoft.SunriseBaseGame_", StringComparison.OrdinalIgnoreCase) ||
                Target.StartsWith(@"shell:AppsFolder\Microsoft.624F8B84B80_", StringComparison.OrdinalIgnoreCase))
                return true;

            string title = string.Concat(Name.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)).ToLowerInvariant();
            return new[] { "forzahorizon", "极限竞速地平线", "極限競速地平線" }.Any(prefix =>
                title.StartsWith(prefix, StringComparison.Ordinal) && title.Length > prefix.Length &&
                title[prefix.Length] is '4' or '5' or '6' &&
                (title.Length == prefix.Length + 1 || !char.IsDigit(title[prefix.Length + 1])));
        }
    }

    public void Launch()
    {
        if (Target.StartsWith(@"shell:AppsFolder\", StringComparison.Ordinal))
        {
            var explorer = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            explorer.ArgumentList.Add(Target);
            Process.Start(explorer)?.Dispose();
            return;
        }

        var start = new ProcessStartInfo(Target) { UseShellExecute = true };
        foreach (string argument in Arguments ?? [])
            start.ArgumentList.Add(argument);
        if (Path.IsPathFullyQualified(Target))
        {
            if (!File.Exists(Target))
                throw new FileNotFoundException(L10n.Text("游戏启动文件已不存在。请刷新游戏库。"));
            start.WorkingDirectory = Path.GetDirectoryName(Target) ?? "";
        }
        Process.Start(start)?.Dispose();
    }
}

internal static partial class GameCatalog
{
    private static readonly HttpClient CoverClient = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 131072 };

    public static InstalledGame[] Scan()
    {
        var games = new Dictionary<string, InstalledGame>(StringComparer.OrdinalIgnoreCase);
        TryScan(() => ScanSteam(games));
        TryScan(() => ScanEpic(games));
        TryScan(() => ScanGog(games));
        TryScan(() => ScanXbox(games));
        TryScan(() => ScanRiot(games));
        TryScan(() => ScanBattleNet(games));
        TryScan(() => ScanUbisoft(games));
        TryScan(() => ScanStartMenuGames(games, Environment.SpecialFolder.Programs));
        TryScan(() => ScanStartMenuGames(games, Environment.SpecialFolder.CommonPrograms));
        return games.Values.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(game => game.Platform).ToArray();
    }

    private static void ScanSteam(Dictionary<string, InstalledGame> games)
    {
        string? steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrWhiteSpace(steam) || !Directory.Exists(steam))
            steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        if (!Directory.Exists(steam))
            return;
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        foreach (string folders in new[] { Path.Combine(steam, "steamapps", "libraryfolders.vdf"), Path.Combine(steam, "config", "libraryfolders.vdf") })
        {
            TryScan(() =>
            {
                if (!File.Exists(folders))
                    return;
                foreach (var (key, value) in ValvePairs(File.ReadAllText(folders)))
                    if ((key.Equals("path", StringComparison.OrdinalIgnoreCase) || uint.TryParse(key, out _)) && Path.IsPathFullyQualified(value))
                        libraries.Add(value);
            });
        }

        string artDirectory = Path.Combine(steam, "appcache", "librarycache");
        foreach (string library in libraries)
        foreach (string manifest in Files(Path.Combine(library, "steamapps"), "appmanifest_*.acf"))
        {
            TryScan(() =>
            {
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (key, value) in ValvePairs(File.ReadAllText(manifest)))
                    fields.TryAdd(key, value);
                if (!fields.TryGetValue("appid", out string? id) || !uint.TryParse(id, out uint appId) || appId == 228980 ||
                    !fields.TryGetValue("name", out string? name) || string.IsNullOrWhiteSpace(name) ||
                    name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase) ||
                    !fields.TryGetValue("StateFlags", out string? rawState) || !uint.TryParse(rawState, out uint state) || (state & 4) == 0 ||
                    !fields.TryGetValue("installdir", out string? folder) || string.IsNullOrWhiteSpace(folder) || Path.GetFileName(folder) != folder ||
                    !Directory.Exists(Path.Combine(library, "steamapps", "common", folder)))
                    return;
                string cdn = $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{appId}";
                games.TryAdd($"steam:{appId}", new(name, "Steam", $"steam://rungameid/{appId}",
                    SteamCover(artDirectory, appId) ?? $"{cdn}/library_600x900.jpg", FallbackArtwork: $"{cdn}/header.jpg", CoverAppId: appId));
            });
        }
    }

    private static string? SteamCover(string cache, uint appId)
    {
        string portrait = Path.Combine(cache, $"{appId}_library_600x900.jpg");
        if (File.Exists(portrait))
            return portrait;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint };
        string currentCache = Path.Combine(cache, appId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (Directory.Exists(currentCache))
        {
            string? cover = Directory.EnumerateFiles(currentCache, "library_600x900*.jpg", options).FirstOrDefault()
                ?? Directory.EnumerateFiles(currentCache, "library_capsule.jpg", options).FirstOrDefault()
                ?? Directory.EnumerateFiles(currentCache, "header.jpg", options).FirstOrDefault();
            if (cover is not null)
                return cover;
        }
        string landscape = Path.Combine(cache, $"{appId}_header.jpg");
        return File.Exists(landscape) ? landscape : null;
    }

    public static async Task<Uri?> GetSteamCoverAsync(uint appId)
    {
        string query = JsonSerializer.Serialize(new
        {
            ids = new[] { new { appid = appId } },
            context = new { language = "english", country_code = "US", steam_realm = 1 },
            data_request = new { include_assets = true }
        });
        try
        {
            string url = "https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(query);
            using var info = JsonDocument.Parse(await CoverClient.GetStringAsync(url).ConfigureAwait(false));
            JsonElement items = info.RootElement.GetProperty("response").GetProperty("store_items");
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("appid", out JsonElement id) || !id.TryGetUInt32(out uint returned) || returned != appId ||
                    !item.TryGetProperty("assets", out JsonElement assets))
                    continue;
                string? file = JsonText(assets, "library_capsule") ?? JsonText(assets, "header");
                if (file is { Length: > 0 and <= 180 } && !file.Contains("..", StringComparison.Ordinal) &&
                    file.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '_' or '-'))
                    return new Uri($"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{appId}/{file}");
            }
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or
            InvalidOperationException or KeyNotFoundException) { }
        return null;
    }

    private static void ScanEpic(Dictionary<string, InstalledGame> games)
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        foreach (string path in Files(directory, "*.item"))
        {
            TryScan(() =>
            {
                using var manifest = JsonDocument.Parse(File.ReadAllText(path));
                var item = manifest.RootElement;
                string? app = JsonText(item, "AppName");
                string? name = JsonText(item, "DisplayName");
                string? install = JsonText(item, "InstallLocation");
                string? launch = JsonText(item, "LaunchExecutable");
                string? main = JsonText(item, "MainGameAppName");
                if (app is null || name is null || install is null || launch is null ||
                    (item.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True) ||
                    (!string.IsNullOrEmpty(main) && !main.Equals(app, StringComparison.Ordinal)) ||
                    !Path.IsPathFullyQualified(install) || !File.Exists(Path.Combine(install, launch)))
                    return;
                string? catalog = JsonText(item, "CatalogItemId");
                string? ns = JsonText(item, "CatalogNamespace");
                string appTarget = catalog is not null && ns is not null ? $"{ns}:{catalog}:{app}" : app;
                string uri = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(appTarget)}?action=launch&silent=true";
                games.TryAdd($"epic:{app}", new(name, "Epic Games", uri));
            });
        }
    }

    private static void ScanGog(Dictionary<string, InstalledGame> games)
    {
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var localMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var root = localMachine.OpenSubKey(@"SOFTWARE\GOG.com\Games");
            foreach (string id in root?.GetSubKeyNames() ?? [])
            {
                TryScan(() =>
                {
                    using var item = root?.OpenSubKey(id);
                    string? name = item?.GetValue("gameName") as string;
                    string? path = item?.GetValue("path") as string;
                    string? exe = item?.GetValue("exe") as string;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe))
                        return;
                    string target = Path.IsPathFullyQualified(exe) ? exe : Path.Combine(path ?? "", exe);
                    if (Path.IsPathFullyQualified(target) && File.Exists(target))
                        games.TryAdd($"gog:{id}", new(name, "GOG", target));
                });
            }
        }
    }

    private static void ScanXbox(Dictionary<string, InstalledGame> games)
    {
        var gameConfigs = new Dictionary<string, (XElement Config, string Path)>(StringComparer.OrdinalIgnoreCase);
        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady))
        {
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(drive.Name, "XboxGames") };
            TryScan(() =>
            {
                string marker = Path.Combine(drive.Name, ".GamingRoot");
                if (!File.Exists(marker) || new FileInfo(marker).Length is < 10 or > 4096)
                    return;
                var data = File.ReadAllBytes(marker);
                string relative = Encoding.Unicode.GetString(data, 8, data.Length - 8).TrimEnd('\0').TrimStart('\\', '/');
                if (relative.Length > 0 && !Path.IsPathRooted(relative) && !relative.Split('\\', '/').Contains(".."))
                    roots.Add(Path.Combine(drive.Name, relative));
            });
            foreach (string root in roots)
            foreach (string installation in Directories(root))
            {
                TryScan(() =>
                {
                    string content = Path.Combine(installation, "Content");
                    XElement? config = LoadXml(Path.Combine(content, "MicrosoftGame.config"));
                    string? packageName = config?.Elements().FirstOrDefault(node => node.Name.LocalName == "Identity")?.Attribute("Name")?.Value;
                    if (packageName is not null)
                        gameConfigs.TryAdd(packageName, (config!, content));
                });
            }
        }

        foreach (var package in new PackageManager().FindPackagesForUser(""))
        {
            TryScan(() =>
            {
                if (package.IsFramework || package.IsResourcePackage)
                    return;
                gameConfigs.TryGetValue(package.Id.Name, out var installedConfig);
                XElement? config = installedConfig.Config;
                string? root = null;
                TryScan(() => root = package.InstalledLocation.Path);
                if (config is null && root is not null)
                    TryScan(() => config = LoadXml(Path.Combine(root, "MicrosoftGame.config")));
                if (config is null && !package.Id.Name.StartsWith("Microsoft.Minecraft", StringComparison.OrdinalIgnoreCase))
                    return;

                string? expectedId = config?.Descendants().FirstOrDefault(node => node.Name.LocalName == "Executable"
                    && node.Attribute("IsDevOnly")?.Value != "true")?.Attribute("Id")?.Value;
                XElement[] applications = [];
                if (root is not null)
                    TryScan(() => applications = LoadXml(Path.Combine(root, "AppxManifest.xml"))?.Descendants()
                        .Where(node => node.Name.LocalName == "Application" && node.Attribute("Id") is not null).ToArray() ?? []);
                string? appId = applications.FirstOrDefault(node => node.Attribute("Id")?.Value == expectedId)?.Attribute("Id")?.Value
                    ?? applications.FirstOrDefault()?.Attribute("Id")?.Value ?? expectedId;
                if (string.IsNullOrWhiteSpace(appId))
                    return;
                XElement? visuals = config?.Descendants().FirstOrDefault(node => node.Name.LocalName == "ShellVisuals");
                string name = package.DisplayName;
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                    name = visuals?.Attribute("DefaultDisplayName")?.Value ?? package.Id.Name;
                string aumid = $"{package.Id.FamilyName}!{appId}";
                XElement? packageVisuals = applications.FirstOrDefault(app => app.Attribute("Id")?.Value == appId)?.Elements()
                    .FirstOrDefault(node => node.Name.LocalName == "VisualElements");
                string? cover = ManifestImage(installedConfig.Path ?? root, visuals?.Attribute("StoreLogo")?.Value)
                    ?? ManifestImage(installedConfig.Path ?? root, visuals?.Attribute("Square150x150Logo")?.Value)
                    ?? ManifestImage(root, packageVisuals?.Attribute("Square150x150Logo")?.Value);
                games.TryAdd($"xbox:{aumid}", new(name, "Xbox / Microsoft Store", $@"shell:AppsFolder\{aumid}", cover));
            });
        }
    }

    private static string? ManifestImage(string? root, string? relativePath)
    {
        if (root is null || string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            return null;
        string path = Path.GetFullPath(relativePath, root);
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return null;
        if (File.Exists(path))
            return path;
        string directory = Path.GetDirectoryName(path)!;
        return Files(directory, Path.GetFileNameWithoutExtension(path) + ".*" + Path.GetExtension(path))
            .OrderByDescending(file => new FileInfo(file).Length).FirstOrDefault();
    }

    private static void ScanStartMenuGames(Dictionary<string, InstalledGame> games, Environment.SpecialFolder folder)
    {
        string programs = Environment.GetFolderPath(folder);
        if (programs.Length == 0)
            return;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
        string root = Path.Combine(programs, "Games");
        if (Directory.Exists(root))
            foreach (string file in Directory.EnumerateFiles(root, "*.lnk", options))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!games.Values.Any(game => game.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    games.TryAdd($"shortcut:{name}", new(name, "Windows 游戏快捷方式", file));
            }
    }

    private static (string Key, string Value)[] ValvePairs(string text) => ValvePairRegex().Matches(text)
        .Select(match => (match.Groups[1].Value, match.Groups[2].Value.Replace(@"\\", @"\").Replace("\\\"", "\""))).ToArray();

    [GeneratedRegex(@"""([^""\r\n]+)""[ \t\r\n]+""((?:\\.|[^""\\\r\n])*)""")]
    private static partial Regex ValvePairRegex();

    private static string? JsonText(JsonElement item, string key) => item.ValueKind == JsonValueKind.Object &&
        item.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(property.GetString())
            ? property.GetString() : null;

    private static XElement? LoadXml(string path)
    {
        if (!File.Exists(path))
            return null;
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 2_000_000 });
        return XElement.Load(reader);
    }

    private static string[] Files(string directory, string pattern)
    {
        string[] files = [];
        TryScan(() => files = Directory.Exists(directory) ? Directory.GetFiles(directory, pattern) : []);
        return files;
    }

    private static string[] Directories(string directory)
    {
        string[] directories = [];
        TryScan(() => directories = Directory.Exists(directory) ? Directory.GetDirectories(directory) : []);
        return directories;
    }

    private static void TryScan(Action scan)
    {
        try { scan(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException or JsonException
            or XmlException or System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException or Win32Exception) { }
    }
}
