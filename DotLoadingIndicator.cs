using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;

namespace DS5Dongle.Settings;

internal sealed class DotLoadingIndicator : Grid
{
    private readonly Storyboard animation = new() { RepeatBehavior = RepeatBehavior.Forever };
    private readonly Func<bool> animationsEnabled;
    private bool active;
    private bool loaded;
    private bool running;

    public DotLoadingIndicator(Brush color, double size, Func<bool> animationsEnabled)
    {
        this.animationsEnabled = animationsEnabled;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        Visibility = Visibility.Collapsed;
        IsHitTestVisible = false;

        var transform = new CompositeTransform();
        var orbit = new Canvas
        {
            Width = size, Height = size,
            RenderTransform = transform, RenderTransformOrigin = new Windows.Foundation.Point(.5, .5)
        };
        Children.Add(orbit);
        foreach (var dot in LoadingDotPattern.Dots)
            AddDot(dot.X, dot.Y, dot.Diameter, dot.Opacity);

        AddAnimation(nameof(CompositeTransform.Rotation), 0, 360, LoadingDotPattern.CycleSeconds);
        double halfCycle = LoadingDotPattern.CycleSeconds / 2;
        AddAnimation(nameof(CompositeTransform.ScaleX), 1, LoadingDotPattern.MinimumScale, halfCycle, pulse: true);
        AddAnimation(nameof(CompositeTransform.ScaleY), 1, LoadingDotPattern.MinimumScale, halfCycle, pulse: true);

        Loaded += (_, _) => { loaded = true; UpdateAnimation(); };
        Unloaded += (_, _) => { loaded = false; UpdateAnimation(); };

        void AddDot(double x, double y, double diameter, double opacity)
        {
            var dot = new Ellipse { Width = size * diameter, Height = size * diameter, Fill = color, Opacity = opacity };
            Canvas.SetLeft(dot, size * x - dot.Width / 2);
            Canvas.SetTop(dot, size * y - dot.Height / 2);
            orbit.Children.Add(dot);
        }

        void AddAnimation(string property, double from, double to, double seconds, bool pulse = false)
        {
            var track = new DoubleAnimation
            {
                From = from, To = to, Duration = new Duration(TimeSpan.FromSeconds(seconds)), AutoReverse = pulse,
                EnableDependentAnimation = true
            };
            if (pulse)
                track.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
            Storyboard.SetTarget(track, transform);
            Storyboard.SetTargetProperty(track, property);
            animation.Children.Add(track);
        }
    }

    public bool IsActive
    {
        get => active;
        set
        {
            if (active == value)
                return;
            active = value;
            Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            UpdateAnimation();
        }
    }

    private void UpdateAnimation()
    {
        bool shouldRun = active && loaded && animationsEnabled();
        if (shouldRun == running)
            return;
        running = shouldRun;
        if (running)
            animation.Begin();
        else
            animation.Stop();
    }
}
