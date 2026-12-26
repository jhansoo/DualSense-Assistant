using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, FrameworkElement> featureAnchors = new(StringComparer.Ordinal);
    private FeatureMatch[] featureSuggestions = [];

    private static readonly (string Route, string Title, string Aliases, string[] Features)[] searchablePages =
    [
        ("device", "Home", "设备 首页 controller connection USB", ["网页配置工具", "手柄四声道"]),
        ("games", "游戏库", "游戏 games Steam Xbox Epic", []),
        ("lighting", "光条", "RGB LED 灯条 lightbar breathing", ["自定义光条", "灯光效果", "光条颜色", "循环周期（秒）"]),
        ("extra", "电池", "battery charging 电量 充电", ["低电量弹窗", "低电量阈值（%）", "充电弹窗", "断开连接弹窗", "弹窗音效", "低电量时闪烁红色", "用玩家指示灯显示电量"]),
        ("debug", "调试", "test diagnostics 陀螺仪 gyro 触摸 touch 按键 input", ["实时输入", "震动与自适应扳机", "DualSense 震动"]),
        ("mouse", "触摸板", "mouse cursor 鼠标 游标", ["启用鼠标模拟", "触摸板速度"]),
        ("audio-vibration", "体感音乐", "music audio haptics 音频转震动", ["手柄四声道", "启用体感音乐", "体感音乐强度"]),
        ("compatibility", "兼容性", "ViGEm Xbox 360 DualShock 4 DS4 emulation NVIDIA 截图 截屏 录屏 screenshot record", ["模拟模式", "转发虚拟手柄震动", "启用 Nintendo Switch 布局", "PS 键打开 Xbox Game Bar", "启用 PS 键捕获", "捕获工具"]),
        ("audio", "反馈与音频", "haptics audio 扬声器 麦克风 蓝牙音频", ["手柄反馈", "触觉反馈增益", "音频路由与增益"]),
        ("performance", "性能与电源", "polling power 轮询 休眠 唤醒", ["USB 兼容性", "电源与指示灯"]),
        ("remap", "按键映射", "remap mapping 交换按键 ○ ×", []),
        ("shortcuts", "快捷键", "shortcut keyboard 热键 键盘", ["手柄快捷键"]),
        ("app", "设置", "preferences settings tray 后台 关闭窗口", ["语言/Language", "应用外观", "界面强调色", "透明磨砂玻璃", "托盘驻留", "手柄导航", "应用更新", "DS5 Dongle 更新", "关于", "开源许可证"])
    ];

    private sealed record FeatureMatch(GalaxyNavButton Page, string? Anchor, string Label);

    private IEnumerable<FeatureMatch> FindFeatures(string input)
    {
        string query = input.Trim();
        if (query.Length == 0)
            yield break;

        foreach (var (route, title, aliases, features) in searchablePages)
        {
            var target = sidebarItems.FirstOrDefault(item => Equals(item.Tag, route));
            if (target is null || !target.IsEnabled)
                continue;

            string localizedPage = T(title);
            if (Matches(title) || Matches(localizedPage) || Matches(aliases))
                yield return new FeatureMatch(target, null, localizedPage);
            foreach (string feature in features)
            {
                string localizedFeature = T(feature);
                if (Matches(feature) || Matches(localizedFeature))
                    yield return new FeatureMatch(target, feature, $"{localizedFeature} · {localizedPage}");
            }
        }

        bool Matches(string text) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth) >= 0;
    }

    private void OnFeatureSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            return;
        featureSuggestions = FindFeatures(sender.Text).Take(12).ToArray();
        sender.ItemsSource = featureSuggestions.Select(match => match.Label).ToArray();
    }

    private void OnFeatureSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (session is null || busy)
            return;
        FeatureMatch? match = args.ChosenSuggestion is string label
            ? featureSuggestions.FirstOrDefault(candidate => candidate.Label == label)
            : FindFeatures(args.QueryText).FirstOrDefault();
        if (match is null)
            return;

        sender.Text = "";
        featureSuggestions = [];
        sender.ItemsSource = null;
        SelectPage(match.Page);
        if (match.Anchor == "开源许可证")
            OpenLicenses();
        else if (match.Anchor is string anchor && featureAnchors.TryGetValue(anchor, out var element))
            DispatcherQueue.TryEnqueue(() => { if (element.IsLoaded) element.StartBringIntoView(); });
    }
}
