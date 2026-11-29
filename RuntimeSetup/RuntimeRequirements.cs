using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace DS5Dongle.RuntimeSetup
{
    internal sealed class RuntimeRequirement
    {
        internal readonly string Name, FileName, Arguments;
        internal readonly Func<bool> IsPresent;
        internal readonly Func<HttpClient, CancellationToken, Task<InstallerSource>> GetSource;

        internal RuntimeRequirement(string name, string fileName, string arguments, Func<bool> isPresent,
            Func<HttpClient, CancellationToken, Task<InstallerSource>> getSource)
        {
            Name = name;
            FileName = fileName;
            Arguments = arguments;
            IsPresent = isPresent;
            GetSource = getSource;
        }
    }

    internal sealed class InstallerSource
    {
        internal readonly Uri Uri;
        internal readonly string Sha512;

        internal InstallerSource(string url, string sha512 = null)
        {
            Uri = new Uri(url);
            Sha512 = sha512;
        }
    }

    internal static class RuntimeRequirements
    {
        // Keep this release in sync with the Windows App SDK versions in the app project.
        private static readonly Version AppRuntimeVersion = new Version(2, 7, 0, 0);
        private const string AppRuntimeFamily = "Microsoft.WindowsAppRuntime.2_8wekyb3d8bbwe";
        private const string DesktopReleaseFeed = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json";

        internal static readonly RuntimeRequirement[] Items =
        {
            new RuntimeRequirement("Microsoft Visual C++ x64", "vc_redist.x64.exe", "/norestart", VisualCppAvailable,
                (http, token) => Task.FromResult(new InstallerSource("https://aka.ms/vc14/vc_redist.x64.exe"))),
            new RuntimeRequirement(".NET 10 Desktop Runtime x64", "windowsdesktop-runtime-x64.exe", "/norestart", DesktopRuntimeAvailable, DesktopSetupSource),
            new RuntimeRequirement("Windows App Runtime 2.7 x64", "WindowsAppRuntimeInstall-x64.exe", "", WindowsAppRuntimeAvailable,
                (http, token) => Task.FromResult(new InstallerSource("https://aka.ms/windowsappsdk/2.7/2.7.0/windowsappruntimeinstall-x64.exe")))
        };

        internal static bool AllPresent { get { return Items.All(item => item.IsPresent()); } }

        private static bool VisualCppAvailable()
        {
            return new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" }
                .All(file => File.Exists(Path.Combine(Environment.SystemDirectory, file)));
        }

        private static bool DesktopRuntimeAvailable()
        {
            string root = Environment.GetEnvironmentVariable("DOTNET_ROOT_X64") ?? Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (string.IsNullOrWhiteSpace(root))
            {
                try
                {
                    root = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\dotnet\Setup\InstalledVersions\x64", "InstallLocation", null) as string;
                }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (string.IsNullOrWhiteSpace(root))
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
            return HasSharedFramework(root, "Microsoft.WindowsDesktop.App", "System.Drawing.Common.dll") &&
                HasSharedFramework(root, "Microsoft.NETCore.App", "System.Private.CoreLib.dll");
        }

        private static bool HasSharedFramework(string root, string framework, string assembly)
        {
            string directory = Path.Combine(root, "shared", framework);
            if (!Directory.Exists(directory))
                return false;
            return Directory.EnumerateDirectories(directory, "10.0.*").Any(path =>
            {
                Version version;
                return Version.TryParse(Path.GetFileName(path), out version) && version.Major == 10 && version.Minor == 0 &&
                    File.Exists(Path.Combine(path, assembly));
            });
        }

        private static bool WindowsAppRuntimeAvailable()
        {
            uint count = 0, length = 0;
            const int insufficientBuffer = 122;
            int status = GetPackagesByPackageFamily(AppRuntimeFamily, ref count, IntPtr.Zero, ref length, IntPtr.Zero);
            if (status == 0)
                return false;
            if (status != insufficientBuffer)
                throw new System.ComponentModel.Win32Exception(status);

            IntPtr names = Marshal.AllocHGlobal(checked((int)count * IntPtr.Size));
            IntPtr storage = IntPtr.Zero;
            try
            {
                storage = Marshal.AllocHGlobal(checked((int)length * sizeof(char)));
                status = GetPackagesByPackageFamily(AppRuntimeFamily, ref count, names, ref length, storage);
                if (status != 0)
                    throw new System.ComponentModel.Win32Exception(status);
                for (int index = 0; index < count; index++)
                {
                    string[] fullName = Marshal.PtrToStringUni(Marshal.ReadIntPtr(names, index * IntPtr.Size)).Split('_');
                    Version version;
                    if (fullName.Length >= 3 && fullName[2] == "x64" && Version.TryParse(fullName[1], out version) && version >= AppRuntimeVersion)
                        return true;
                }
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(storage);
                Marshal.FreeHGlobal(names);
            }
        }

        private static async Task<InstallerSource> DesktopSetupSource(HttpClient client, CancellationToken cancellation)
        {
            using (var response = await MicrosoftInstaller.Get(client, new Uri(DesktopReleaseFeed), HttpCompletionOption.ResponseContentRead, cancellation))
                return ParseDesktopSetupSource(await response.Content.ReadAsStringAsync());
        }

        internal static InstallerSource ParseDesktopSetupSource(string json)
        {
            var parser = new JavaScriptSerializer { MaxJsonLength = 12 * 1024 * 1024 };
            var feed = parser.DeserializeObject(json) as Dictionary<string, object>;
            if (feed == null)
                throw new InvalidDataException(".NET release metadata");
            foreach (var release in ((object[])feed["releases"]).OfType<Dictionary<string, object>>())
            {
                if (!Equals(release["release-version"], feed["latest-release"]))
                    continue;
                var desktop = (Dictionary<string, object>)release["windowsdesktop"];
                var file = ((object[])desktop["files"]).OfType<Dictionary<string, object>>().First(entry =>
                    Equals(entry["rid"], "win-x64") && Equals(entry["name"], "windowsdesktop-runtime-win-x64.exe"));
                string hash = file["hash"] as string;
                if (hash == null || hash.Length != 128)
                    throw new InvalidDataException(".NET Desktop Runtime SHA-512");
                return new InstallerSource((string)file["url"], hash);
            }
            throw new InvalidDataException(".NET Desktop Runtime x64");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr fullNames, ref uint bufferLength, IntPtr buffer);
    }
}
