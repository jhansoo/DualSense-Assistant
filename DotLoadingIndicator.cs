using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using VectorPath = Microsoft.UI.Xaml.Shapes.Path;

namespace DS5Dongle.Settings;

public sealed class DotLoadingIndicator : Grid
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(DotLoadingIndicator),
        new PropertyMetadata(false, (sender, args) => ((DotLoadingIndicator)sender).UpdateVisibility()));

    private const double Center = OneUiProgressMotion.Viewport / 2;
    private const double DotRadius = OneUiProgressMotion.Diameter / 2;
    private static readonly Color Blue = FromArgb(OneUiProgressMotion.Blue);
    private static readonly Color Green = FromArgb(OneUiProgressMotion.Green);

    private readonly (VectorPath Shape, int X, int Y)[] dots;
    private readonly DispatcherQueueTimer timer;
    private readonly UISettings systemUi = new();
    private bool loaded;
    private long animationStartedAt;
    private Task minimumDisplay = Task.CompletedTask;

    public DotLoadingIndicator() : this(24) { }

    public DotLoadingIndicator(double size)
    {
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        Visibility = Visibility.Collapsed;
        IsHitTestVisible = false;

        var orbit = new Canvas
        {
            Width = OneUiProgressMotion.Viewport,
            Height = OneUiProgressMotion.Viewport,
        };
        dots =
        [
            (CreateDot(Blue), 0, -1),
            (CreateDot(Green), 1, 0),
            (CreateDot(Blue), 0, 1),
            (CreateDot(Blue), -1, 0),
        ];
        foreach (var dot in dots)
            orbit.Children.Add(dot.Shape);
        Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = orbit });

        DrawFrame(0);
        timer = DispatcherQueue.CreateTimer();
        timer.IsRepeating = true;
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) => DrawFrame(
            Stopwatch.GetElapsedTime(animationStartedAt).TotalMilliseconds % OneUiProgressMotion.DurationMilliseconds);
        Loaded += (_, _) =>
        {
            loaded = true;
            systemUi.AnimationsEnabledChanged += AnimationsEnabledChanged;
            // A newly created card may have started loading before joining the visual tree.
            if (Visibility == Visibility.Visible)
                minimumDisplay = OneUiProgressMotion.MinimumDisplayAsync();
            UpdateAnimation();
        };
        Unloaded += (_, _) =>
        {
            systemUi.AnimationsEnabledChanged -= AnimationsEnabledChanged;
            loaded = false;
            timer.Stop();
            minimumDisplay = Task.CompletedTask;
            if (!IsActive)
                Visibility = Visibility.Collapsed;
            DrawFrame(0);
        };
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    // Owners that replace the page or open a dialog must wait before obscuring the indicator.
    internal async Task WaitForMinimumAsync()
    {
        while (!minimumDisplay.IsCompleted)
            await minimumDisplay;
    }

    private async void UpdateVisibility()
    {
        if (IsActive)
        {
            Visibility = Visibility.Visible;
            minimumDisplay = OneUiProgressMotion.MinimumDisplayAsync();
        }
        else
        {
            await WaitForMinimumAsync();
            if (IsActive)
                return;
            Visibility = Visibility.Collapsed;
        }
        UpdateAnimation();
    }

    private void AnimationsEnabledChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args) =>
        DispatcherQueue.TryEnqueue(UpdateAnimation);

    private void UpdateAnimation()
    {
        bool shouldAnimate = (loaded || IsLoaded) && Visibility == Visibility.Visible && systemUi.AnimationsEnabled;
        if (shouldAnimate && !timer.IsRunning)
        {
            animationStartedAt = Stopwatch.GetTimestamp();
            DrawFrame(0);
            timer.Start();
        }
        else if (!shouldAnimate && timer.IsRunning)
        {
            timer.Stop();
            DrawFrame(0);
        }
    }

    private void DrawFrame(double milliseconds)
    {
        OneUiProgressMotion.At(milliseconds, out double radius, out double degrees);
        // Compute the orbit directly, including when a compact Viewbox is remeasured.
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        foreach (var (shape, x, y) in dots)
        {
            Canvas.SetLeft(shape, Center - DotRadius + (x * cos - y * sin) * radius);
            Canvas.SetTop(shape, Center - DotRadius + (x * sin + y * cos) * radius);
        }
    }

    private static Color FromArgb(int color) =>
        Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);

    private static VectorPath CreateDot(Color color)
    {
        // The source draws a four-segment cubic oval at 4x scale.
        var figure = new PathFigure
        {
            StartPoint = new Point(9, 0),
            IsClosed = true,
            Segments = new PathSegmentCollection
            {
                Curve(13.972, 0, 18, 4.028, 18, 9),
                Curve(18, 13.972, 13.972, 18, 9, 18),
                Curve(4.028, 18, 0, 13.972, 0, 9),
                Curve(0, 4.028, 4.028, 0, 9, 0),
            },
        };
        return new VectorPath
        {
            Width = OneUiProgressMotion.Diameter,
            Height = OneUiProgressMotion.Diameter,
            Data = new PathGeometry { Figures = new PathFigureCollection { figure } },
            Fill = new SolidColorBrush(color),
        };
    }

    private static BezierSegment Curve(double x1, double y1, double x2, double y2, double x3, double y3) =>
        new() { Point1 = new Point(x1, y1), Point2 = new Point(x2, y2), Point3 = new Point(x3, y3) };
}
