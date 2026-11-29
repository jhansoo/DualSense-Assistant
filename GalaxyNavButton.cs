using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DS5Dongle.Settings;

public sealed class GalaxyNavButton : ToggleButton
{
    public static readonly DependencyProperty IconTemplateProperty = DependencyProperty.Register(
        nameof(IconTemplate), typeof(DataTemplate), typeof(GalaxyNavButton), new PropertyMetadata(null));

    public static readonly DependencyProperty LabelVisibilityProperty = DependencyProperty.Register(
        nameof(LabelVisibility), typeof(Visibility), typeof(GalaxyNavButton), new PropertyMetadata(Visibility.Visible));

    public DataTemplate? IconTemplate
    {
        get => (DataTemplate?)GetValue(IconTemplateProperty);
        set => SetValue(IconTemplateProperty, value);
    }

    public Visibility LabelVisibility
    {
        get => (Visibility)GetValue(LabelVisibilityProperty);
        set => SetValue(LabelVisibilityProperty, value);
    }
}
