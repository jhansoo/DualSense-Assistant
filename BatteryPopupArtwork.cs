using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DS5Dongle.Settings;

internal enum BatteryEvent { Low, ChargerConnected, ChargerDisconnected, Disconnected }

internal static class BatteryPopupArtwork
{
    public const int Width = 406;
    public const int Height = 112;

    public static void Draw(Graphics graphics, float scale, BatteryEvent kind, string title, string controller, int? percent)
    {
        graphics.Clear(Color.Transparent);
        graphics.ScaleTransform(scale, scale);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        var bounds = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using var outline = new GraphicsPath();
        outline.AddRoundedRectangle(bounds, new SizeF(17, 17));
        using var background = new LinearGradientBrush(bounds, Color.FromArgb(30, 42, 67), Color.FromArgb(22, 25, 43), 35);
        graphics.FillPath(background, outline);

        Color accent = kind switch
        {
            BatteryEvent.ChargerConnected => Color.FromArgb(127, 220, 195),
            BatteryEvent.Low => Color.FromArgb(255, 207, 116),
            _ => Color.FromArgb(191, 205, 230)
        };
        var ring = new RectangleF(26, 24, 64, 64);
        using var ringBorder = new Pen(Color.FromArgb(70, 88, 122), 4);
        using var ringFill = new SolidBrush(Color.FromArgb(36, 48, 72));
        graphics.FillEllipse(ringFill, ring);
        graphics.DrawEllipse(ringBorder, ring);
        if (percent is int level && level > 0)
        {
            using var meter = new Pen(accent, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (level >= 100)
                graphics.DrawEllipse(meter, ring);
            else
                graphics.DrawArc(meter, ring, -90, level * 3.6f);
        }

        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var iconFont = new Font("Segoe Fluent Icons", 23, FontStyle.Regular, GraphicsUnit.Pixel);
        using var titleFont = new Font("Segoe UI Semibold", 16, FontStyle.Regular, GraphicsUnit.Pixel);
        using var detailFont = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        using var batteryText = new SolidBrush(accent);
        using var detailText = new SolidBrush(Color.FromArgb(190, 202, 220));
        graphics.DrawString("\uE7FC", iconFont, Brushes.White, new RectangleF(26, 34, 64, 23), center);
        graphics.DrawString(percent.HasValue ? $"{percent}%" : "—", detailFont, batteryText, new RectangleF(26, 61, 64, 19), center);

        const float left = 113;
        const int textWidth = Width - (int)left - 17;
        using var lines = new StringFormat { FormatFlags = StringFormatFlags.LineLimit, Trimming = StringTrimming.EllipsisCharacter };
        float titleHeight = Math.Min(59, graphics.MeasureString(title, titleFont, textWidth, lines).Height);
        float top = (Height - titleHeight - 22) / 2;
        graphics.DrawString(title, titleFont, Brushes.White, new RectangleF(left, top, textWidth, titleHeight + 1), lines);
        graphics.DrawString(controller, detailFont, detailText, new RectangleF(left, top + titleHeight + 3, textWidth, 19), lines);
    }
}
