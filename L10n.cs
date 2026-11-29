using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DS5Dongle.Settings;

internal static class L10n
{
    public static readonly string[] Codes = ["zh-Hans", "zh-Hant", "en", "ko", "ja", "vi", "es", "th", "yue-HK", "fr"];
    public static readonly string[] LanguageNames = ["简体中文（中国大陆）", "正體中文（臺灣）", "English", "한국어", "日本語",
        "Tiếng Việt", "Español", "ไทย", "粵語（香港）", "Français"];
    private static readonly Lazy<Dictionary<string, string[]>> Translations = new(Load);
    private static readonly Lazy<Dictionary<string, string[]>> ThaiAndFrench = new(() => ReadTable("Translations.th-fr.txt", 3));
    private static readonly Lazy<Dictionary<string, string[]>> HongKong = new(() => ReadTable("Translations.yue-HK.txt", 2));
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Traditional = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Cantonese = new();
    public static int Index { get; private set; }
    public static string Language => Codes[Index];

    public static void Select(string? code) => Index = Math.Max(0, Array.IndexOf(Codes, code));

    public static string Text(string key)
    {
        int index = Index;
        if (index == 0 || key.Length == 0 || LanguageNames.Contains(key))
            return key;
        if (index == 1)
            return Traditional.GetOrAdd(key, ToTraditional);
        if (index == 8 && HongKong.Value.TryGetValue(key, out string[]? cantonese))
            return cantonese[0];
        if (index is 7 or 9 && ThaiAndFrench.Value.TryGetValue(key, out string[]? localeValues))
            return localeValues[index == 7 ? 0 : 1];
        if (index != 8 && Translations.Value.TryGetValue(key, out string[]? values))
            return values[index < 7 ? index - 2 : 0];
        if (key.EndsWith('…'))
            return Text(key[..^1]) + '…';
        if (key.StartsWith("方向键 ", StringComparison.Ordinal))
            return Text("方向键") + key[3..];
        if (key.StartsWith("左 ", StringComparison.Ordinal) || key.StartsWith("右 ", StringComparison.Ordinal))
            return Format(key[..2] + "{0}", key[2..]);
        return index == 8 ? Cantonese.GetOrAdd(key, ToCantonese) : key;
    }

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.GetCultureInfo(Language == "yue-HK" ? "zh-HK" : Language), Text(key), args);

    private static Dictionary<string, string[]> Load()
    {
        var translations = ReadTable("Translations.txt", 6);
        foreach (var (key, value) in ReadTable("Translations.1.5.txt", 6))
            translations[key] = value;
        foreach (var (key, value) in ReadTable("Translations.1.6.txt", 6))
            translations[key] = value;
        foreach (var (key, value) in ReadTable("Translations.1.7.txt", 6))
            translations[key] = value;
        foreach (var (key, value) in ReadTable("Translations.1.8.txt", 6))
            translations[key] = value;
        foreach (var (key, value) in ReadTable("Translations.1.9.txt", 6))
            translations[key] = value;
        foreach (var (key, value) in ReadTable("Translations.AppUpdates.txt", 6))
            translations[key] = value;
        return translations;
    }

    private static Dictionary<string, string[]> ReadTable(string fileName, int columnCount)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"DS5Dongle.Settings.{fileName}")
            ?? throw new InvalidOperationException("Embedded translations were not found.");
        using var reader = new StreamReader(stream);
        var data = new Dictionary<string, string[]>(StringComparer.Ordinal);
        while (reader.ReadLine() is string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                continue;
            string[] columns = line.Split('|');
            if (columns.Length == columnCount)
                data[columns[0]] = columns[1..];
        }
        return data;
    }

    private static string ToTraditional(string source)
    {
        string phrase = ConvertChinese(source, "zh-TW");
        return phrase.Replace("配置", "設定", StringComparison.Ordinal)
            .Replace("固件", "韌體", StringComparison.Ordinal).Replace("閃存", "快閃記憶體", StringComparison.Ordinal)
            .Replace("軟件", "軟體", StringComparison.Ordinal).Replace("默認", "預設", StringComparison.Ordinal)
            .Replace("信息", "資訊", StringComparison.Ordinal).Replace("源代碼", "原始碼", StringComparison.Ordinal)
            .Replace("源碼", "原始碼", StringComparison.Ordinal).Replace("採樣", "取樣", StringComparison.Ordinal)
            .Replace("屏幕", "螢幕", StringComparison.Ordinal).Replace("彈窗", "通知視窗", StringComparison.Ordinal);
    }

    private static string ToCantonese(string source)
    {
        string phrase = ConvertChinese(source, "zh-HK");
        return phrase.Replace("手柄", "控制器", StringComparison.Ordinal)
            .Replace("鼠標", "滑鼠", StringComparison.Ordinal).Replace("觸控板", "觸摸板", StringComparison.Ordinal)
            .Replace("固件", "韌體", StringComparison.Ordinal).Replace("閃存", "快閃記憶體", StringComparison.Ordinal)
            .Replace("屏幕", "熒幕", StringComparison.Ordinal).Replace("電纜", "接線", StringComparison.Ordinal)
            .Replace("信息", "資訊", StringComparison.Ordinal).Replace("設置", "設定", StringComparison.Ordinal)
            .Replace("默認", "預設", StringComparison.Ordinal).Replace("彈窗", "彈出通知", StringComparison.Ordinal)
            .Replace("這台", "這部", StringComparison.Ordinal)
            .Replace("光條", "燈條", StringComparison.Ordinal).Replace("保存", "儲存", StringComparison.Ordinal)
            .Replace("停止試播", "停止預覽", StringComparison.Ordinal);
    }

    private static string ConvertChinese(string source, string locale)
    {
        if (!source.Any(c => c is >= '\u3400' and <= '\u9FFF'))
            return source;
        var buffer = new char[source.Length * 2];
        int written = LCMapStringEx(locale, 0x04000000, source, source.Length, buffer, buffer.Length, 0, 0, 0);
        return written > 0 ? new string(buffer, 0, written) : source;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        [Out] char[] buffer, int bufferLength, nint version, nint reserved, nint sortHandle);
}
