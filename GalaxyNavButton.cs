using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DS5Dongle.Settings;

public sealed class GalaxyNavButton : ToggleButton
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(GalaxyNavButton), new PropertyMetadata(""));

    public static readonly DependencyProperty LabelVisibilityProperty = DependencyProperty.Register(
        nameof(LabelVisibility), typeof(Visibility), typeof(GalaxyNavButton), new PropertyMetadata(Visibility.Visible));

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public Visibility LabelVisibility
    {
        get => (Visibility)GetValue(LabelVisibilityProperty);
        set => SetValue(LabelVisibilityProperty, value);
    }
}
