using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private static readonly SolidColorBrush Invisible = new(Colors.Transparent);
    private bool mapEdge;
    private DongleSession? mapSession;
    private int mapSource = 8;

    private void RenderControllerMap(DongleSession? current)
    {
        if (mapSession != current)
        {
            mapSession = current;
            mapEdge = current?.Device.Model == "DualSense Edge";
            mapSource = 8;
        }

        byte[] mappings = current?.Draft.Remap ?? Enumerable.Range(0, Shortcut.ButtonCount + 1).Select(i => (byte)i).ToArray();
        bool canEdit = current?.Draft.Remap is not null;
        bool picking = false;
        int count = 0;
        var modelPicker = Choice("手柄型号", Indexed(["DualSense", "DualSense Edge"]), mapEdge ? 1 : 0);
        var mapHeader = new StackPanel { Spacing = 6 };
        var guidance = Secondary("");
        var countLabel = Secondary("");
        var drawing = new Viewbox { Stretch = Stretch.Uniform, MaxWidth = 737 };
        var visualPanel = new StackPanel { Spacing = 12 };
        var inspector = new StackPanel { Spacing = 12 };
        var hotspots = new List<Button>();

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mapHeader.Children.Add(new TextBlock { Text = T("手柄按键图"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 17 });
        mapHeader.Children.Add(countLabel);
        header.Children.Add(mapHeader);
        Grid.SetColumn(modelPicker, 1);
        modelPicker.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(modelPicker);
        visualPanel.Children.Add(header);
        visualPanel.Children.Add(guidance);
        visualPanel.Children.Add(drawing);
        var credit = SourceLink("示意图来源 · dualsense-tester", "https://github.com/daidr/dualsense-tester");
        credit.HorizontalAlignment = HorizontalAlignment.Right;
        visualPanel.Children.Add(credit);

        var visualCard = new Border { Style = ResourceStyle("SettingsCard"), Child = visualPanel };
        var editCard = new Border { Style = ResourceStyle("SettingsCard"), Child = inspector };
        var workspace = new Grid { ColumnSpacing = 12 };
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(276) });
        workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        workspace.Children.Add(visualCard);
        workspace.Children.Add(editCard);
        Grid.SetColumn(editCard, 1);
        workspace.SizeChanged += (_, args) =>
        {
            bool narrow = args.NewSize.Width < 660;
            workspace.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 276);
            Grid.SetColumn(editCard, narrow ? 0 : 1);
            Grid.SetRow(editCard, narrow ? 1 : 0);
            workspace.RowSpacing = narrow ? 12 : 0;
        };

        var commands = new CommandBar { DefaultLabelPosition = CommandBarDefaultLabelPosition.Right,
            Background = Invisible, IsDynamicOverflowEnabled = true };
        var read = new AppBarButton { Icon = new SymbolIcon(Symbol.Refresh), Label = T("重新读取"), IsEnabled = canEdit };
        read.Click += OnReload;
        var apply = new AppBarButton { Icon = new SymbolIcon(Symbol.Accept), Label = T("应用") };
        apply.Click += OnApply;
        var reset = new AppBarButton { Icon = new SymbolIcon(Symbol.Undo), Label = T("重置映射"), IsEnabled = canEdit };
        reset.Click += async (_, _) =>
        {
            if (!await ConfirmAsync("重置按键映射？", "所有按键将恢复原始输出。你可以检查后再应用。", "重置映射"))
                return;
            for (int i = 0; i < mappings.Length; i++)
                mappings[i] = (byte)i;
            picking = false;
            RefreshInspector();
        };
        var save = new AppBarButton { Icon = new SymbolIcon(Symbol.Save), Label = T("写入闪存"), IsEnabled = canEdit };
        save.Click += OnSave;
        var swap = new AppBarButton { Icon = new FontIcon { Glyph = "\uE8AB" }, Label = T("交换 ○ 和 ×"), IsEnabled = canEdit };
        swap.Click += (_, _) =>
        {
            bool swapped = mappings[Shortcut.CrossButton] == Shortcut.CircleButton && mappings[Shortcut.CircleButton] == Shortcut.CrossButton;
            mappings[Shortcut.CrossButton] = (byte)(swapped ? Shortcut.CrossButton : Shortcut.CircleButton);
            mappings[Shortcut.CircleButton] = (byte)(swapped ? Shortcut.CircleButton : Shortcut.CrossButton);
            picking = false;
            RefreshInspector();
            Notify("已更新按键映射草稿", "应用或写入闪存后，映射会在手柄上生效。", InfoBarSeverity.Informational);
        };
        foreach (var command in new[] { read, reset, swap, apply, save })
            commands.PrimaryCommands.Add(command);

        void Select(int source)
        {
            mapSource = source;
            picking = false;
            RefreshInspector();
        }

        void MapTo(int output)
        {
            mappings[mapSource] = (byte)output;
            picking = false;
            RefreshInspector();
        }

        void RefreshInspector()
        {
            int target = mappings[mapSource];
            int[] changed = Enumerable.Range(0, count).Where(i => mappings[i] != i).ToArray();
            countLabel.Text = F("已修改 {0} 项", changed.Length);
            guidance.Text = picking ? F("在图上选择 {0} 要输出的按键。按 Esc 取消。", MapLabel(mapSource))
                : T("点击手柄图上的按键，再指定它应输出的目标按键。");
            for (int i = 0; i < hotspots.Count; i++)
            {
                bool selected = i == mapSource;
                bool mapped = picking && i == target && !selected;
                var hotspot = hotspots[i];
                hotspot.Background = selected ? new SolidColorBrush(ColorHelper.FromArgb(78, accent.Color.R, accent.Color.G, accent.Color.B))
                    : mapped ? new SolidColorBrush(ColorHelper.FromArgb(70, 65, 180, 131)) : Invisible;
                hotspot.BorderBrush = selected ? accent : mapped ? new SolidColorBrush(Colors.SeaGreen)
                    : mappings[i] != i ? new SolidColorBrush(ColorHelper.FromArgb(130, accent.Color.R, accent.Color.G, accent.Color.B)) : Invisible;
                AutomationProperties.SetName(hotspot, picking ? F("映射输出为 {0}", MapLabel(i)) : F("编辑 {0} 的映射", MapLabel(i)));
            }

            inspector.Children.Clear();
            var route = Readout($"{MapLabel(mapSource)}  →  {MapLabel(target)}");
            route.MaxWidth = double.PositiveInfinity;
            route.TextAlignment = TextAlignment.Center;
            inspector.Children.Add(new Border { Style = ResourceStyle("SettingsCard"), Child = route });
            if (!canEdit)
                inspector.Children.Add(Secondary(current is null ? "连接设备后即可修改映射。" : "当前固件没有按键映射配置接口。"));

            var sources = Enumerable.Range(0, count).Select(i => new SettingChoice(i, MapLabel(i)));
            var sourceChoice = Choice("源按键", sources, mapSource);
            sourceChoice.Header = T("源按键");
            sourceChoice.SelectionChanged += (_, _) =>
            {
                if (sourceChoice.SelectedItem is SettingChoice choice && choice.Value != mapSource)
                    Select(choice.Value);
            };
            inspector.Children.Add(sourceChoice);

            var targets = Enumerable.Range(0, count).Append(Shortcut.ButtonCount).Append(target).Distinct()
                .Select(i => new SettingChoice(i, i == mapSource ? F("{0} · 默认", MapLabel(i)) : MapLabel(i)));
            var targetChoice = Choice("映射输出", targets, target);
            targetChoice.Header = T("映射输出");
            targetChoice.IsEnabled = canEdit;
            targetChoice.SelectionChanged += (_, _) =>
            {
                if (targetChoice.SelectedItem is SettingChoice choice && mappings[mapSource] != choice.Value)
                    MapTo(choice.Value);
            };
            inspector.Children.Add(targetChoice);
            var pick = Button(picking ? "取消选择" : "在图上选择", (_, _) =>
            {
                picking = !picking;
                RefreshInspector();
                if (picking)
                    hotspots[mapSource].Focus(FocusState.Programmatic);
            });
            pick.IsEnabled = canEdit;
            inspector.Children.Add(pick);
            var restore = Button("恢复此按键", (_, _) => MapTo(mapSource));
            restore.IsEnabled = canEdit && target != mapSource;
            inspector.Children.Add(restore);
            inspector.Children.Add(new TextBlock { Text = T("已修改的映射"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });

            if (changed.Length == 0)
                inspector.Children.Add(Secondary("当前使用默认的一对一映射。"));
            else
                foreach (int source in changed)
                    inspector.Children.Add(Button($"{MapLabel(source)} → {MapLabel(mappings[source])}", (_, _) => Select(source)));
            reset.IsEnabled = canEdit && mappings.Where((output, index) => output != index).Any();
            apply.IsEnabled = canEdit && current!.HasDraft;
            UpdateActions();
        }

        void BuildArtwork()
        {
            count = mapEdge ? Shortcut.ButtonCount : 23;
            if (mapSource >= count)
                mapSource = 8;
            var canvas = new Canvas { Width = mapEdge ? 1313 : 1117, Height = mapEdge ? 1037 : 892 };
            canvas.Children.Add(ControllerArtwork(mapEdge, canvas.Width, canvas.Height));
            hotspots.Clear();
            foreach (var point in ControllerHotspots(mapEdge, canvas.Width, canvas.Height))
            {
                int index = hotspots.Count;
                var button = new Button { Style = ResourceStyle("ControllerHotspot"), Width = point.Width, Height = point.Height,
                    CornerRadius = new CornerRadius(point.Corner), UseSystemFocusVisuals = true };
                Canvas.SetLeft(button, point.X - point.Width / 2);
                Canvas.SetTop(button, point.Y - point.Height / 2);
                ToolTipService.SetToolTip(button, MapLabel(index));
                button.Click += (_, _) =>
                {
                    if (picking && canEdit) MapTo(index);
                    else Select(index);
                };
                hotspots.Add(button);
                canvas.Children.Add(button);
            }
            drawing.Child = canvas;
            RefreshInspector();
        }

        workspace.KeyDown += (_, args) =>
        {
            if (picking && args.Key == VirtualKey.Escape)
            {
                picking = false;
                RefreshInspector();
                args.Handled = true;
            }
        };
        modelPicker.SelectionChanged += (_, _) =>
        {
            mapEdge = modelPicker.SelectedIndex == 1;
            picking = false;
            BuildArtwork();
        };
        PageContent.Children.Add(commands);
        PageContent.Children.Add(workspace);
        BuildArtwork();
    }

    private static string MapLabel(int i) => i == Shortcut.ButtonCount ? T("禁用") : T(Shortcut.ButtonNames[i]);

    private static Image ControllerArtwork(bool edge, double width, double height)
    {
        var asset = new Uri(edge ? "ms-appx:///Assets/dualsense-edge.svg" : "ms-appx:///Assets/dualsense.svg");
        return new Image { Source = new SvgImageSource(asset), Width = width, Height = height,
            Stretch = Stretch.Fill, IsHitTestVisible = false };
    }

    private readonly record struct Hotspot(double X, double Y, double Width, double Height, double Corner);

    private static IEnumerable<Hotspot> ControllerHotspots(bool edge, double width, double height)
    {
        double centerX = width * (edge ? .219 : .160);
        double centerY = height * (edge ? .404 : .401);
        double span = width * (edge ? .166 : .208);
        double arm = span * .30;
        double corner = (span - arm) / 2;
        double step = (arm + corner) / 2;
        (int X, int Y)[] directions = [(0,-1), (1,-1), (1,0), (1,1), (0,1), (-1,1), (-1,0), (-1,-1)];
        foreach (var (x, y) in directions)
            yield return new(centerX + x * step, centerY + y * step, x == 0 ? arm : corner, y == 0 ? arm : corner, 14);

        // Locations follow the proportions of the artwork's fitted view box.
        (double X, double Y, double W, double H, double R)[] parts = edge
            ? [(71.5,40.5,6.6,8,36), (78.1,48.9,6.6,8,36), (84.8,40.5,6.6,8,36), (78.1,32,6.6,8,36),
               (21.8,20.8,13,4,19), (78.3,20.8,13,4,19), (22,10.5,13,9,18), (78.1,10.5,13,9,18),
               (28.6,27.8,3,6,14), (71,27.8,3,6,14), (35.6,56.1,11,14,52), (64.4,56.1,11,14,52),
               (50,55.5,7,7,18), (50,32.5,36,24,30), (50,62.2,6,3,14), (35.6,70.6,8,6,14),
               (64.4,70.6,8,6,14), (32.5,89,11,8,16), (67.5,89,11,8,16)]
            : [(77.4,40.1,6.6,8,36), (83.6,48,6.6,8,36), (89.9,40.1,6.6,8,36), (83.6,32.3,6.6,8,36),
               (17.7,17.6,13,4,19), (82.4,17.6,13,4,19), (17.7,7.2,13,11,20), (82.4,7.2,13,11,20),
               (24.2,25.5,3.4,7,15), (75.8,25.5,3.4,7,15), (31.5,59.2,15.6,19,64), (68.3,59.2,15.6,19,64),
               (50,58,8,9,20), (50,30,43,28,32), (50,66.2,6,3,13)];
        foreach (var (x, y, w, h, r) in parts)
            yield return new(x * width / 100, y * height / 100, w * width / 100, h * height / 100, r);
    }
}
