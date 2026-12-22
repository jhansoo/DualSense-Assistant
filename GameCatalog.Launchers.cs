using System.Text.Json;
using Microsoft.Win32;

namespace DS5Dongle.Settings;

internal static partial class GameCatalog
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static void ScanRiot(Dictionary<string, InstalledGame> games)
    {
        string riot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games");
        string clientInstalls = Path.Combine(riot, "RiotClientInstalls.json");
        if (!File.Exists(clientInstalls))
            return;
        using var installs = JsonDocument.Parse(File.ReadAllText(clientInstalls));
        string? client = JsonText(installs.RootElement, "rc_default") ?? JsonText(installs.RootElement, "rc_live");
        if (client is null || !Path.IsPathFullyQualified(client) || !File.Exists(client))
            return;

        foreach (string folder in Directories(Path.Combine(riot, "Metadata")))
        {
            TryScan(() =>
            {
                string identity = Path.GetFileName(folder);
                string[] parts = identity.Split('.', 2);
                if (parts.Length != 2)
                    return;
                string product = parts[0];
                string patchline = parts[1];
                string? name = product switch
                {
                    "league_of_legends" => "League of Legends",
                    "valorant" => "VALORANT",
                    "teamfighttactics" => "Teamfight Tactics",
                    "bacon" or "legends_of_runeterra" => "Legends of Runeterra",
                    "2xko" => "2XKO",
                    _ => null
                };
                if (name is null || patchline.Length == 0 || !patchline.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                    return;

                string config = Path.Combine(folder, $"{identity}.product_settings.yaml");
                if (!File.Exists(config))
                    return;
                const string key = "product_install_full_path:";
                string? install = File.ReadLines(config).Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith(key, StringComparison.Ordinal));
                string? path = install?[key.Length..].Trim().Trim('"', '\'');
                if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
                    return;
                games.TryAdd($"riot:{identity}", new(name, "Riot Games", client,
                    Arguments: [$"--launch-product={product}", $"--launch-patchline={patchline}"]));
            });
        }
    }

    private static void ScanBattleNet(Dictionary<string, InstalledGame> games)
    {
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            using var registry = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = registry.OpenSubKey(UninstallKey);
            foreach (string id in uninstall?.GetSubKeyNames() ?? [])
            {
                if (id.Equals("Battle.net", StringComparison.OrdinalIgnoreCase))
                    continue;
                TryScan(() =>
                {
                    using var item = uninstall?.OpenSubKey(id);
                    string? name = item?.GetValue("DisplayName") as string;
                    string? path = item?.GetValue("InstallLocation") as string;
                    string? publisher = item?.GetValue("Publisher") as string;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                        publisher is null || !publisher.Contains("Blizzard", StringComparison.OrdinalIgnoreCase) &&
                        !publisher.Contains("Activision", StringComparison.OrdinalIgnoreCase))
                        return;

                    string[] launchers = Files(path, "* Launcher.exe").Where(file =>
                        !Path.GetFileName(file).Equals("Battle.net Launcher.exe", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (launchers.Length != 1)
                        return;
                    bool overwatch = Path.GetFileName(launchers[0]).StartsWith("Overwatch", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("守望先锋") || name.Contains("鬥陣特攻") || name.Contains("Overwatch", StringComparison.OrdinalIgnoreCase);
                    // The Battle.net launcher supplies no portrait. Only reuse the Steam artwork, never its launch target.
                    games.TryAdd($"bnet:{id}", new(name, "Battle.net", launchers[0],
                        overwatch ? "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/2357570/library_600x900.jpg" : null,
                        CoverAppId: overwatch ? 2357570u : null));
                });
            }
        }
    }

    private static void ScanUbisoft(Dictionary<string, InstalledGame> games)
    {
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var installs = registry.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs");
            using var uninstall = registry.OpenSubKey(UninstallKey);
            foreach (string id in installs?.GetSubKeyNames() ?? [])
            {
                if (!uint.TryParse(id, out uint gameId))
                    continue;
                TryScan(() =>
                {
                    using var installed = installs?.OpenSubKey(id);
                    using var details = uninstall?.OpenSubKey($"Uplay Install {id}");
                    string? path = installed?.GetValue("InstallDir") as string ?? details?.GetValue("InstallLocation") as string;
                    if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
                        return;
                    string? name = details?.GetValue("DisplayName") as string ?? installed?.GetValue("Name") as string;
                    if (string.IsNullOrWhiteSpace(name))
                        name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                    if (name.Length > 0)
                        games.TryAdd($"uplay:{gameId}", new(name, "Ubisoft Connect", $"uplay://launch/{gameId}"));
                });
            }
        }
    }
}
