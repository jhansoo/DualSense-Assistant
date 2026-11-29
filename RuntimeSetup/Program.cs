using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DS5Dongle.RuntimeSetup
{
    internal static class Program
    {
        private const string AppName = "DualSense Assistant";

        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app", AppName + ".exe");
            try
            {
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
                window.ClientSize = new Size(408, 110);
                window.StartPosition = FormStartPosition.CenterScreen;
                window.FormBorderStyle = FormBorderStyle.FixedDialog;
                window.MaximizeBox = window.MinimizeBox = false;
                var label = new Label { Location = new Point(20, 20), Size = new Size(368, 42) };
                var progress = new ProgressBar { Location = new Point(20, 73), Size = new Size(368, 12), Style = ProgressBarStyle.Marquee };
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
                        cancel.Token.ThrowIfCancellationRequested();
                        completed = true;
                    }
                    catch (Exception error)
                    {
                        if (!cancel.IsCancellationRequested)
                            MessageBox.Show(window, Local("运行库准备未完成。请检查网络和安装结果，再重新打开软件。\n\n",
                                "Runtime setup did not finish. Check the connection and the installer, then open the app again.\n\n") + error.Message,
                                AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    finally
                    {
                        running = false;
                        window.Close();
                    }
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
