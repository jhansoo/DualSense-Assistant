using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private sealed class ControllerDebugView : UserControl
    {
        private const int PlotWidth = 310;
        private const int PlotHeight = 104;
        private const int PlotSamples = 80;
        private readonly Hotspot[] geometry;
        private readonly Border[] buttonHighlights;
        private readonly Ellipse leftStick;
        private readonly Ellipse rightStick;
        private readonly Ellipse firstContact;
        private readonly Ellipse secondContact;
        private readonly TextBlock connection;
        private readonly TextBlock buttons;
        private readonly TextBlock touches;
        private readonly TextBlock acceleration;
        private readonly TextBlock[] gyroValues;
        private readonly ProgressBar leftTrigger;
        private readonly ProgressBar rightTrigger;
        private readonly Polyline[] traces;
        private readonly Button retry;
        private readonly Queue<SensorAxes> history = new(PlotSamples);
        private bool hadFrame;
        public event Action? RetryRequested;

        public ControllerDebugView(bool edge, SolidColorBrush accent, bool connected)
        {
            var canvas = new Canvas { Width = edge ? 1313 : 1117, Height = edge ? 1037 : 892, IsHitTestVisible = false };
            canvas.Children.Add(ControllerArtwork(edge, canvas.Width, canvas.Height));
            geometry = ControllerHotspots(edge, canvas.Width, canvas.Height).ToArray();
            buttonHighlights = geometry.Select(point => MakeHighlight(point, accent)).ToArray();
            foreach (Border body in buttonHighlights)
                canvas.Children.Add(body);
            leftStick = MakeDot(accent, 26);
            rightStick = MakeDot(accent, 26);
            firstContact = MakeDot(accent, 30);
            secondContact = MakeDot(new SolidColorBrush(ColorHelper.FromArgb(255, 43, 181, 150)), 30);
            foreach (Ellipse dot in new[] { leftStick, rightStick, firstContact, secondContact })
                canvas.Children.Add(dot);

            var controllerPanel = new StackPanel { Spacing = 8 };
            controllerPanel.Children.Add(Heading(edge ? "DualSense Edge" : "DualSense"));
            connection = Secondary(connected ? "等待手柄输入…" : "等待连接");
            controllerPanel.Children.Add(connection);
            retry = Button("重试读取", (_, _) =>
            {
                retry!.Visibility = Visibility.Collapsed;
                connection.Text = T("等待手柄输入…");
                RetryRequested?.Invoke();
            });
            retry.Visibility = Visibility.Collapsed;
            controllerPanel.Children.Add(retry);
            controllerPanel.Children.Add(new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxWidth = 660 });
            buttons = Secondary(F("当前按下：{0}", "—"));
            controllerPanel.Children.Add(buttons);
            touches = Secondary("触摸板：未触摸");
            controllerPanel.Children.Add(touches);

            var sensorPanel = new StackPanel { Spacing = 10 };
            sensorPanel.Children.Add(Heading("陀螺仪"));
            sensorPanel.Children.Add(Secondary("最近约 2.5 秒，显示传感器原始值。"));
            var plot = new Canvas { Width = PlotWidth, Height = PlotHeight };
            var axis = new Line { X1 = 0, X2 = PlotWidth, Y1 = PlotHeight / 2, Y2 = PlotHeight / 2,
                StrokeThickness = 1, Stroke = new SolidColorBrush(ColorHelper.FromArgb(130, 124, 138, 160)) };
            plot.Children.Add(axis);
            var palette = new[] { new SolidColorBrush(ColorHelper.FromArgb(255, 225, 109, 99)),
                new SolidColorBrush(ColorHelper.FromArgb(255, 51, 160, 123)),
                new SolidColorBrush(ColorHelper.FromArgb(255, 70, 143, 235)) };
            traces = palette.Select(brush => new Polyline { Stroke = brush, StrokeThickness = 1.8 }).ToArray();
            foreach (Polyline trace in traces)
                plot.Children.Add(trace);
            sensorPanel.Children.Add(new Viewbox { Child = plot, Stretch = Stretch.Uniform, MaxWidth = PlotWidth });
            gyroValues = new TextBlock[3];
            var axisValues = new Grid { ColumnSpacing = 9 };
            for (int i = 0; i < 3; i++)
            {
                axisValues.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gyroValues[i] = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = palette[i],
                    Text = $"{(char)('X' + i)} —" };
                Grid.SetColumn(gyroValues[i], i);
                axisValues.Children.Add(gyroValues[i]);
            }
            sensorPanel.Children.Add(axisValues);
            sensorPanel.Children.Add(Heading("加速度计"));
            acceleration = Secondary("X —   Y —   Z —");
            sensorPanel.Children.Add(acceleration);
            sensorPanel.Children.Add(Heading("扳机行程"));
            leftTrigger = TriggerGauge(sensorPanel, "L2");
            rightTrigger = TriggerGauge(sensorPanel, "R2");

            var surface = new Grid { ColumnSpacing = 12 };
            surface.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            surface.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var diagramCard = new Border { Style = ResourceStyle("SettingsCard"), Child = controllerPanel };
            var sensorCard = new Border { Style = ResourceStyle("SettingsCard"), Child = sensorPanel };
            surface.Children.Add(diagramCard);
            surface.Children.Add(sensorCard);
            Grid.SetColumn(sensorCard, 1);
            surface.SizeChanged += (_, args) =>
            {
                bool stacked = args.NewSize.Width < 645;
                surface.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
                Grid.SetColumn(sensorCard, stacked ? 0 : 1);
                Grid.SetRow(sensorCard, stacked ? 1 : 0);
                surface.RowSpacing = stacked ? 12 : 0;
            };
            Content = surface;
        }

        public void ShowReadError(string? details)
        {
            Update(null, 0);
            connection.Text = string.IsNullOrWhiteSpace(details) ? T("读取手柄输入失败") : $"{T("读取手柄输入失败")} · {details}";
            retry.Visibility = Visibility.Visible;
        }

        public void Update(ControllerFrame? frame, int presses)
        {
            if (frame is null)
            {
                if (hadFrame)
                    ClearInput();
                return;
            }

            if (!hadFrame)
                connection.Text = T("正在接收手柄输入");
            hadFrame = true;
            int lit = frame.Buttons | presses;
            for (int i = 0; i < buttonHighlights.Length; i++)
                buttonHighlights[i].Visibility = VisibilityFor((lit & (1 << i)) != 0);
            int showing = lit & ((1 << buttonHighlights.Length) - 1);
            buttons.Text = F("当前按下：{0}", showing == 0 ? "—" : string.Join(" · ", Enumerable.Range(0, buttonHighlights.Length)
                .Where(i => (showing & (1 << i)) != 0).Select(MapLabel)));

            PlaceStick(leftStick, geometry[18], frame.LeftX, frame.LeftY);
            PlaceStick(rightStick, geometry[19], frame.RightX, frame.RightY);
            PlaceContact(firstContact, geometry[21], frame.Finger1);
            PlaceContact(secondContact, geometry[21], frame.Finger2);
            var contacts = new List<string>(2);
            if (frame.Finger1 is TouchContact first)
                contacts.Add(F("触点 {0}：X {1} / Y {2}", 1, first.X, first.Y));
            if (frame.Finger2 is TouchContact second)
                contacts.Add(F("触点 {0}：X {1} / Y {2}", 2, second.X, second.Y));
            touches.Text = !frame.HasMotion ? T("触摸板：不可用")
                : contacts.Count > 0 ? string.Join("  ·  ", contacts) : T("触摸板：未触摸");
            leftTrigger.Value = frame.LeftTrigger;
            rightTrigger.Value = frame.RightTrigger;
            if (!frame.HasMotion)
            {
                acceleration.Text = "X —   Y —   Z —";
                for (int i = 0; i < 3; i++)
                {
                    gyroValues[i].Text = $"{(char)('X' + i)} —";
                    traces[i].Points.Clear();
                }
                history.Clear();
                return;
            }
            acceleration.Text = $"X {frame.Acceleration.X}   Y {frame.Acceleration.Y}   Z {frame.Acceleration.Z}";
            gyroValues[0].Text = $"X {frame.Gyro.X}";
            gyroValues[1].Text = $"Y {frame.Gyro.Y}";
            gyroValues[2].Text = $"Z {frame.Gyro.Z}";
            DrawMotion(frame.Gyro);
        }

        private void DrawMotion(SensorAxes sample)
        {
            if (history.Count == PlotSamples)
                history.Dequeue();
            history.Enqueue(sample);
            int scale = 700;
            foreach (var point in history)
                scale = Math.Max(scale, Math.Max(Math.Abs((int)point.X), Math.Max(Math.Abs((int)point.Y), Math.Abs((int)point.Z))));
            var x = new PointCollection();
            var y = new PointCollection();
            var z = new PointCollection();
            int index = PlotSamples - history.Count;
            foreach (var point in history)
            {
                double pixel = PlotWidth * index++ / (double)(PlotSamples - 1);
                x.Add(new Point(pixel, PlotHeight / 2.0 - PlotHeight * .44 * point.X / scale));
                y.Add(new Point(pixel, PlotHeight / 2.0 - PlotHeight * .44 * point.Y / scale));
                z.Add(new Point(pixel, PlotHeight / 2.0 - PlotHeight * .44 * point.Z / scale));
            }
            traces[0].Points = x;
            traces[1].Points = y;
            traces[2].Points = z;
        }

        private void ClearInput()
        {
            hadFrame = false;
            connection.Text = T("等待手柄输入…");
            buttons.Text = F("当前按下：{0}", "—");
            touches.Text = T("触摸板：未触摸");
            acceleration.Text = "X —   Y —   Z —";
            for (int i = 0; i < 3; i++)
            {
                gyroValues[i].Text = $"{(char)('X' + i)} —";
                traces[i].Points.Clear();
            }
            history.Clear();
            foreach (var element in buttonHighlights.Cast<FrameworkElement>().Concat([leftStick, rightStick, firstContact, secondContact]))
                element.Visibility = Visibility.Collapsed;
            leftTrigger.Value = rightTrigger.Value = 0;
        }

        private static ProgressBar TriggerGauge(StackPanel panel, string label)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(Secondary(label));
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            var gauge = new ProgressBar { Minimum = 0, Maximum = 255, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(gauge, label);
            Grid.SetColumn(gauge, 1);
            row.Children.Add(gauge);
            var percent = Readout("0%");
            Grid.SetColumn(percent, 2);
            row.Children.Add(percent);
            gauge.ValueChanged += (_, args) => percent.Text = F("{0:0}%", args.NewValue * 100 / 255);
            panel.Children.Add(row);
            return gauge;
        }

        private static TextBlock Heading(string title) => new() { Text = T(title), FontSize = 17, TextWrapping = TextWrapping.Wrap,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

        private static Border MakeHighlight(Hotspot part, SolidColorBrush accent)
        {
            var color = accent.Color;
            var body = new Border { Width = part.Width, Height = part.Height, CornerRadius = new CornerRadius(part.Corner),
                Background = new SolidColorBrush(ColorHelper.FromArgb(115, color.R, color.G, color.B)), BorderBrush = accent,
                BorderThickness = new Thickness(4), Visibility = Visibility.Collapsed };
            Canvas.SetLeft(body, part.X - part.Width / 2);
            Canvas.SetTop(body, part.Y - part.Height / 2);
            return body;
        }

        private static Ellipse MakeDot(Brush fill, int size) => new() { Width = size, Height = size, Fill = fill,
            Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 3, Visibility = Visibility.Collapsed };

        private static void PlaceStick(Ellipse dot, Hotspot point, byte x, byte y) => PlaceDot(dot,
            point.X + (x - 127.5) / 127.5 * point.Width * .29, point.Y + (y - 127.5) / 127.5 * point.Height * .29);

        private static void PlaceContact(Ellipse dot, Hotspot pad, TouchContact? contact)
        {
            if (contact is not TouchContact touch)
            {
                dot.Visibility = Visibility.Collapsed;
                return;
            }
            double x = Math.Clamp(touch.X / (double)(TouchContact.Width - 1), 0, 1) - .5;
            double y = Math.Clamp(touch.Y / (double)(TouchContact.Height - 1), 0, 1) - .5;
            PlaceDot(dot, pad.X + x * pad.Width * .84, pad.Y + y * pad.Height * .8);
        }

        private static void PlaceDot(Ellipse dot, double x, double y)
        {
            Canvas.SetLeft(dot, x - dot.Width / 2);
            Canvas.SetTop(dot, y - dot.Height / 2);
            dot.Visibility = Visibility.Visible;
        }
    }
}
