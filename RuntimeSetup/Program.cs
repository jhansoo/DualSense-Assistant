using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DS5Dongle.RuntimeSetup
{
    internal static class Program
    {
        private const string AppName = "DualSense Assistant";

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app", AppName + ".exe");
            try
            {
                if (args.Length > 0 && args[0] == "--apply-update")
                {
                    ApplyUpdate(args);
                    return;
                }

                if (!File.Exists(executable))
                    throw new FileNotFoundException(Local("找不到主程序。请保留精简版目录中的全部文件。", "The application is missing. Keep all the files in the slim release folder together."));

                bool acquired;
                using (var setup = new Mutex(true, @"Local\DualSenseAssistant.RuntimeSetup", out acquired))
                {
                    if (!acquired)
                        return;
                    try
                    {
                        if (!RuntimeRequirements.AllPresent && !InstallRuntimes())
                            return;
                        Process.Start(new ProcessStartInfo(executable)
                        {
                            UseShellExecute = false,
                            WorkingDirectory = Path.GetDirectoryName(executable)
                        }).Dispose();
                    }
                    finally { setup.ReleaseMutex(); }
                }
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void ApplyUpdate(string[] args)
        {
            int processId;
            const string prefix = "DualSense.Assistant_";
            const string suffix = "-Setup.exe";
            Version version;
            if (args.Length != 8 || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out processId) ||
                processId <= 0 || args[2] != Path.GetFileName(args[2]) ||
                !args[2].StartsWith(prefix, StringComparison.Ordinal) || !args[2].EndsWith(suffix, StringComparison.Ordinal) ||
                !Version.TryParse(args[2].Substring(prefix.Length, args[2].Length - prefix.Length - suffix.Length), out version) ||
                args[3].Length != 64)
                throw new ArgumentException(Local("更新参数无效。", "Invalid update parameters."));

            string installer = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, args[2]);
            Exception failure = null;
            using (var window = new UpdateProgressWindow(AppName, version, args[4]))
            {
                window.Shown += async delegate
                {
                    var minimumDisplay = OneUiProgressMotion.MinimumDisplayAsync();
                    try
                    {
                        await Task.Run(delegate
                        {
                            Process parent;
                            try { parent = Process.GetProcessById(processId); }
                            catch (ArgumentException) { return; }
                            using (parent)
                            {
                                if (!parent.WaitForExit(45000))
                                    throw new IOException(Local("软件尚未退出。请关闭后手动打开这个安装包：\n",
                                        "The app is still open. Close it and open this installer manually:\n") + installer);
                            }
                        });

                        window.SetStatus(args[5]);
                        Process setup;
                        using (var stream = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read))
                        using (var sha256 = SHA256.Create())
                        {
                            byte[] hash = await Task.Run(() => sha256.ComputeHash(stream));
                            string digest = BitConverter.ToString(hash).Replace("-", "");
                            if (!string.Equals(digest, args[3], StringComparison.OrdinalIgnoreCase))
                                throw new IOException(Local("安装包校验失败。请重新检查应用更新。", "Installer verification failed. Check for updates again."));

                            window.SetStatus(args[6]);
                            setup = Process.Start(new ProcessStartInfo(installer, "/S")
                            {
                                UseShellExecute = true,
                                WorkingDirectory = Path.GetDirectoryName(installer)
                            });
                        }
                        if (setup == null)
                            throw new IOException(Local("无法打开安装包。", "Could not open the installer."));
                        using (setup)
                        {
                            await Task.Run(() => setup.WaitForExit());
                            if (setup.ExitCode != 0)
                                throw new IOException(Local("更新未完成。可手动打开这个安装包：\n",
                                    "The update did not finish. You can open this installer manually:\n") + installer);
                        }
                        await minimumDisplay;
                        window.SetStatus(args[7], true);
                        RestartInstalledApp();
                    }
                    catch (Exception error) { failure = error; }
                    await minimumDisplay;
                    window.Finish();
                };
                window.ShowDialog();
            }
            if (failure != null)
                throw new IOException(failure.Message, failure);
        }

        private static void RestartInstalledApp()
        {
            string identity;
            using (var sha256 = SHA256.Create())
                identity = BitConverter.ToString(sha256.ComputeHash(System.Text.Encoding.UTF8.GetBytes(AppName.ToUpperInvariant())))
                    .Replace("-", "").Substring(0, 20);
            string root;
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DSA-" + identity))
                root = key == null ? null : key.GetValue("InstallLocation") as string;
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
                throw new IOException(Local("更新已完成，但无法找到安装目录。请从开始菜单打开 DualSense Assistant。",
                    "The update completed, but the installation directory was not found. Open DualSense Assistant from the Start menu."));
            string launcher = Path.Combine(root, AppName + ".exe");
            if (!File.Exists(Path.Combine(root, "_DSA_Install.ini")) || !File.Exists(launcher))
                throw new IOException(Local("更新已完成，但无法找到启动程序。请从开始菜单打开 DualSense Assistant。",
                    "The update completed, but the launcher was not found. Open DualSense Assistant from the Start menu."));
            using (var process = Process.Start(new ProcessStartInfo(launcher)
            {
                UseShellExecute = false,
                WorkingDirectory = root
            }))
                if (process == null)
                    throw new IOException(Local("更新已完成，但无法重新打开软件。", "The update completed, but the app could not be restarted."));
        }

        private static bool InstallRuntimes()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
            bool completed = false;
            bool running = true;
            using (var cancel = new CancellationTokenSource())
            using (var http = new HttpClient(new HttpClientHandler { MaxAutomaticRedirections = 8 }))
            using (var window = new Form())
            {
                http.Timeout = Timeout.InfiniteTimeSpan;
                http.MaxResponseContentBufferSize = 12L * 1024 * 1024;
                window.Text = AppName;
                window.AutoScaleMode = AutoScaleMode.Dpi;
                window.ClientSize = new Size(408, 84);
                window.StartPosition = FormStartPosition.CenterScreen;
                window.FormBorderStyle = FormBorderStyle.FixedDialog;
                window.MaximizeBox = window.MinimizeBox = false;
                var label = new Label { Location = new Point(61, 18), Size = new Size(327, 48), TextAlign = ContentAlignment.MiddleLeft };
                var progress = new RuntimeLoadingIndicator { Location = new Point(19, 27), Size = new Size(29, 29) };
                window.Controls.Add(label);
                window.Controls.Add(progress);
                window.FormClosing += delegate(object sender, FormClosingEventArgs args)
                {
                    if (!running)
                        return;
                    cancel.Cancel();
                    args.Cancel = true;
                };
                window.Shown += async delegate
                {
                    progress.Start();
                    var minimumDisplay = OneUiProgressMotion.MinimumDisplayAsync();
                    Exception failure = null;
                    try
                    {
                        foreach (RuntimeRequirement item in RuntimeRequirements.Items)
                        {
                            if (item.IsPresent())
                                continue;
                            label.Text = Local("正在下载 ", "Downloading ") + item.Name;
                            await InstallAsync(item, http, label, cancel.Token);
                            if (!item.IsPresent())
                                throw new InvalidOperationException(item.Name + Local(" 尚未安装完成。", " was not detected after setup."));
                        }
                    }
                    catch (Exception error) { failure = error; }
                    await minimumDisplay;
                    completed = failure == null && !cancel.IsCancellationRequested;
                    if (failure != null && !cancel.IsCancellationRequested)
                        MessageBox.Show(window, Local("运行库准备未完成。请检查网络和安装结果，再重新打开软件。\n\n",
                            "Runtime setup did not finish. Check the connection and the installer, then open the app again.\n\n") + failure.Message,
                            AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    running = false;
                    window.Close();
                };
                Application.Run(window);
            }
            return completed;
        }

        private static async Task InstallAsync(RuntimeRequirement item, HttpClient http, Label label, CancellationToken cancellation)
        {
            string folder = Path.Combine(Path.GetTempPath(), "DSAssistant-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string installer = Path.Combine(folder, item.FileName);
            try
            {
                InstallerSource source;
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    deadline.CancelAfter(TimeSpan.FromMinutes(10));
                    source = await item.GetSource(http, deadline.Token);
                    await MicrosoftInstaller.Download(http, source.Uri, installer, deadline.Token);
                }
                await Task.Run(() => MicrosoftInstaller.Verify(installer, source.Sha512));
                cancellation.ThrowIfCancellationRequested();
                label.Text = Local("正在安装 ", "Installing ") + item.Name;
                int exitCode = await Task.Run(() =>
                {
                    using (var process = Process.Start(new ProcessStartInfo(installer, item.Arguments) { UseShellExecute = true, WorkingDirectory = folder }))
                    {
                        if (process == null)
                            throw new InvalidOperationException(Local("未能打开微软安装程序。", "Could not open the Microsoft installer."));
                        process.WaitForExit();
                        return process.ExitCode;
                    }
                });
                cancellation.ThrowIfCancellationRequested();
                if (exitCode == 3010 || exitCode == 1641)
                    throw new InvalidOperationException(Local("请重启 Windows 后再打开软件。", "Restart Windows, then open the app again."));
                if (exitCode != 0 && !item.IsPresent())
                    throw new InvalidOperationException(item.Name + Local(" 安装程序退出代码 ", " installer exit code ") + exitCode);
            }
            finally
            {
                try { File.Delete(installer); Directory.Delete(folder); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static string Local(string chinese, string english)
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? chinese : english;
        }
    }
}
