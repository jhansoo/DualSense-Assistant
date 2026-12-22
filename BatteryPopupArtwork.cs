using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DS5Dongle.Settings;

internal enum BatteryEvent { Low, ChargerConnected, ChargerDisconnected, Disconnected }

internal static class BatteryPopupArtwork
{
    public const int Width = 342;
    public const int Height = 112;

    public static void Draw(Graphics graphics, float scale, BatteryEvent kind, string title, string controller, int? percent)
    {
        graphics.Clear(Color.Transparent);
        graphics.ScaleTransform(scale, scale);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var panel = new GraphicsPath();
        var bounds = new RectangleF(0, 0, Width, Height);
        panel.AddRoundedRectangle(bounds, new SizeF(24, 24));
        using var background = new LinearGradientBrush(bounds,
            Color.FromArgb(218, 38, 44, 57), Color.FromArgb(210, 17, 21, 30), 24);
        graphics.FillPath(background, panel);

        Color accent = kind switch
        {
            BatteryEvent.ChargerConnected => Color.FromArgb(101, 232, 184),
            BatteryEvent.Low => Color.FromArgb(255, 190, 82),
            _ => Color.FromArgb(198, 214, 240)
        };
        using var outline = new Pen(accent, 2.4f) { LineJoin = LineJoin.Round };
        using var body = new GraphicsPath();
        body.AddRoundedRectangle(new RectangleF(26, 43, 46, 26), new SizeF(6, 6));
        graphics.DrawPath(outline, body);
        using var fill = new SolidBrush(accent);
        using var empty = new SolidBrush(Color.FromArgb(55, accent));
        graphics.FillRectangle(fill, 76, 51, 3, 10);
        int segments = Math.Clamp((percent.GetValueOrDefault() + 24) / 25, 0, 4);
        for (int i = 0; i < 4; ++i)
            graphics.FillRectangle(i < segments ? fill : empty, 31 + i * 9.5f, 48, 7.5f, 16);
        if (kind == BatteryEvent.ChargerConnected)
        {
            PointF[] bolt = [new(52, 39), new(40, 57), new(48, 57), new(45, 73), new(59, 53), new(51, 53)];
            using var edge = new Pen(Color.FromArgb(30, 38, 47), 3) { LineJoin = LineJoin.Round };
            graphics.DrawPolygon(edge, bolt);
            graphics.FillPolygon(Brushes.White, bolt);
        }

        using var label = new StringFormat { LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        using var titleFont = new Font("Segoe UI Semibold", 15, FontStyle.Regular, GraphicsUnit.Pixel);
        using var levelFont = new Font("Segoe UI Semibold", 37, FontStyle.Regular, GraphicsUnit.Pixel);
        using var muted = new SolidBrush(Color.FromArgb(224, 230, 241));
        const int left = 100, available = Width - left - 16;
        graphics.DrawString(title, titleFont, muted, new RectangleF(left, 16, available, 28), label);
        if (percent is int level)
            graphics.DrawString($"{level}%", levelFont, Brushes.White, new RectangleF(left - 2, 41, available, 53), label);
        else
            graphics.DrawString(controller, titleFont, Brushes.White, new RectangleF(left, 47, available, 36), label);
    }
}
