using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using IconPath = Microsoft.UI.Xaml.Shapes.Path;

namespace DS5Dongle.Settings;

public sealed class RoundedIcon : UserControl
{
    public static readonly DependencyProperty DrawingProperty = DependencyProperty.Register(
        nameof(Drawing), typeof(DataTemplate), typeof(RoundedIcon),
        new PropertyMetadata(null, (owner, _) => ((RoundedIcon)owner).UpdateDrawing()));

    private readonly Canvas canvas = new() { Width = 24, Height = 24 };

    public DataTemplate? Drawing
    {
        get => (DataTemplate?)GetValue(DrawingProperty);
        set => SetValue(DrawingProperty, value);
    }

    public RoundedIcon()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;

        Content = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
    }

    private void UpdateDrawing()
    {
        canvas.Children.Clear();
        // Each Path must own its geometry. Loading the template creates both objects anew.
        if (Drawing?.LoadContent() is not IconPath outline)
            return;

        outline.StrokeThickness = 1.8;
        outline.StrokeStartLineCap = PenLineCap.Round;
        outline.StrokeEndLineCap = PenLineCap.Round;
        outline.StrokeLineJoin = PenLineJoin.Round;
        outline.SetBinding(Shape.StrokeProperty, new Binding { Source = this, Path = new PropertyPath(nameof(Foreground)) });
        canvas.Children.Add(outline);
    }
}
