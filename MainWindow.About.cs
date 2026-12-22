using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private const string TrademarkNotice = "“DualSense”“PlayStation”“PS5”和“DUALSHOCK”是 Sony Interactive Entertainment Inc. 的商标或注册商标。";
    private StackPanel? aboutOverview;

    private static TextBlock CreateTrademarkNotice()
    {
        var notice = Secondary(TrademarkNotice);
        notice.TextWrapping = TextWrapping.Wrap;
        notice.FontSize = 12;
        return notice;
    }

    private void RenderAbout()
    {
        aboutOverview = new StackPanel { Spacing = 6, Margin = new Thickness(0, 12, 0, 0) };
        var name = new TextBlock { Text = Upstream.AppName, Style = ResourceStyle("GalaxyPageHeading"), FontSize = 21 };
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level2);
        featureAnchors.TryAdd("关于", aboutOverview);
        aboutOverview.Children.Add(name);
        aboutOverview.Children.Add(Secondary(F("Windows 版 {0}", Upstream.AppVersion)));
        var description = Secondary("适用于 Windows 的 DualSense 控制器配置工具。");
        description.Margin = new Thickness(0, 7, 0, 0);
        aboutOverview.Children.Add(description);
        var licenses = new HyperlinkButton { Content = T("开源许可证"), Padding = new Thickness(0, 6, 8, 6),
            HorizontalAlignment = HorizontalAlignment.Left };
        licenses.Click += (_, _) => OpenLicenses();
        var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var github = SourceLink("GitHub", $"https://github.com/{AppUpdates.Repository}");
        github.Padding = licenses.Padding;
        links.Children.Add(licenses);
        links.Children.Add(github);
        aboutOverview.Children.Add(links);
        aboutOverview.Children.Add(CreateTrademarkNotice());
        PageContent.Children.Add(aboutOverview);
    }

    private void OpenLicenses()
    {
        page = "licenses";
        RenderPage();
        PageScroll.ChangeView(null, 0, null, true);
    }

    private void RenderLicenses()
    {
        string baseDirectory = AppContext.BaseDirectory;
        var documents = new List<(string Label, string Path)>
        {
            (T("第三方组件与许可证"), "THIRD-PARTY-NOTICES.md"),
            ("DS5 Dongle · MIT", "LICENSE"),
            ("DualSense Tester · MIT", "ARTWORK-LICENSE.txt"),
            ("NAudio · MIT", "NAudio-LICENSE.txt"),
            ("ViGEm · MIT", "ViGEm-LICENSE.txt")
        };
        string licenseDirectory = Path.Combine(baseDirectory, "Licenses");
        if (Directory.Exists(licenseDirectory))
        {
            foreach (string file in Directory.EnumerateFiles(licenseDirectory, "*.txt", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
            {
                string label = Path.GetRelativePath(licenseDirectory, file).Replace(Path.DirectorySeparatorChar, '/');
                documents.Add((label, file));
            }
        }

        var reader = new StackPanel { Spacing = 10, MaxWidth = 715, HorizontalAlignment = HorizontalAlignment.Stretch };
        var picker = new ComboBox { ItemsSource = documents.Select(document => document.Label).ToArray(),
            SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 550 };
        AutomationProperties.SetName(picker, T("开源许可证"));
        var text = new StackPanel { Spacing = 7 };
        reader.Children.Add(picker);
        reader.Children.Add(text);
        PageContent.Children.Add(reader);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0)
                LoadDocument();
        };
        LoadDocument();

        void LoadDocument()
        {
            text.Children.Clear();
            string path = Path.Combine(baseDirectory, documents[picker.SelectedIndex].Path);
            try
            {
                if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string line in File.ReadLines(path).Where(line => !string.IsNullOrWhiteSpace(line)))
                        text.Children.Add(NoticeParagraph(line));
                }
                else
                {
                    foreach (string[] lines in File.ReadLines(path).Chunk(70))
                        text.Children.Add(new TextBlock { Text = string.Join('\n', lines), TextWrapping = TextWrapping.Wrap,
                            FontSize = 14, IsTextSelectionEnabled = true });
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                text.Children.Clear();
                text.Children.Add(Secondary("完整许可证及版权声明见应用目录中的 THIRD-PARTY-NOTICES.md 和 Licenses 文件夹。"));
            }
        }
    }

    private static TextBlock NoticeParagraph(string line)
    {
        var paragraph = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, IsTextSelectionEnabled = true };
        bool title = line.StartsWith("# ", StringComparison.Ordinal);
        string content = (title ? line[2..] : line.Replace("**", "", StringComparison.Ordinal)
            .Replace("`", "", StringComparison.Ordinal)).Trim();
        if (title)
        {
            paragraph.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            paragraph.FontSize = 18;
        }
        int offset = 0;
        foreach (Match match in Regex.Matches(content, @"\[([^\]]+)\]\((https?://[^\s)]+)\)"))
        {
            if (!Uri.TryCreate(match.Groups[2].Value, UriKind.Absolute, out var uri))
                continue;
            paragraph.Inlines.Add(new Run { Text = content[offset..match.Index] });
            var link = new Hyperlink { NavigateUri = uri };
            link.Inlines.Add(new Run { Text = match.Groups[1].Value });
            paragraph.Inlines.Add(link);
            offset = match.Index + match.Length;
        }
        paragraph.Inlines.Add(new Run { Text = content[offset..] });
        return paragraph;
    }
}
