using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private static readonly object SettingRow = new();
    private GalaxyNavButton[] sidebarItems = [];
    private bool railCompact;
    private bool? preferredRailCompact;
    private RectInt32? titleLanguageRegion;

    private void InitializeGalaxyShell()
    {
        sidebarItems =
        [
            DevicePage, GameLibraryPage, LightingPage, ExtrasPage, DiagnosticsPage, MousePage, AudioVibrationPage,
            CompatibilityPage, AudioPage, PowerPage, RemapPage, ShortcutsPage, SettingsPage
        ];
        Root.ActualThemeChanged += (_, _) => StyleWindowCaption();
        Root.Loaded += (_, _) => ReserveCaptionButtons();
        Root.SizeChanged += (_, _) => ReserveCaptionButtons();
        Chrome.LayoutUpdated += (_, _) => UpdateTitleLanguageRegion();
        StyleWindowCaption();
    }

    private void ReserveCaptionButtons()
    {
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        Chrome.Padding = new Thickness(14, 0, AppWindow.TitleBar.RightInset / scale + 10, 0);
    }

    private void UpdateTitleLanguageRegion()
    {
        if (TitleLanguageButton.Visibility != Visibility.Visible)
        {
            if (titleLanguageRegion is not null)
            {
                InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
                    .ClearRegionRects(NonClientRegionKind.Passthrough);
                titleLanguageRegion = null;
            }
            return;
        }

        if (TitleLanguageButton.XamlRoot is not XamlRoot root ||
            TitleLanguageButton.ActualWidth <= 0 || TitleLanguageButton.ActualHeight <= 0)
            return;

        double scale = root.RasterizationScale;
        Rect bounds = TitleLanguageButton.TransformToVisual(null).TransformBounds(
            new Rect(0, 0, TitleLanguageButton.ActualWidth, TitleLanguageButton.ActualHeight));
        var region = new RectInt32((int)Math.Round(bounds.X * scale), (int)Math.Round(bounds.Y * scale),
            (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale));
        if (titleLanguageRegion.Equals(region))
            return;
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, [region]);
        titleLanguageRegion = region;
    }

    private void StyleWindowCaption()
    {
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        var caption = AppWindow.TitleBar;
        caption.ButtonBackgroundColor = Colors.Transparent;
        caption.ButtonInactiveBackgroundColor = Colors.Transparent;
        caption.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        caption.ButtonInactiveForegroundColor = dark ? Colors.Silver : Colors.DimGray;
    }

    private void OnPaneToggleRequested(object sender, RoutedEventArgs args)
    {
        preferredRailCompact = !railCompact;
        RefreshRailLayout(NavigationShell.ActualWidth);
    }

    private void OnNavigationShellSizeChanged(object sender, SizeChangedEventArgs args) => RefreshRailLayout(args.NewSize.Width);

    private void OnConnectionViewportSizeChanged(object sender, SizeChangedEventArgs args) =>
        ConnectionLayout.Width = Math.Min(args.NewSize.Width, ConnectionLayout.MaxWidth);

    private void RefreshRailLayout(double width)
    {
        if (width <= 0)
            return;
        railCompact = preferredRailCompact ?? width < 890;
        SideRail.Width = railCompact ? 61 : 208;
        Visibility text = VisibilityFor(!railCompact);
        foreach (GalaxyNavButton item in sidebarItems)
            item.LabelVisibility = text;
        SidebarConnectionText.Visibility = SidebarBatteryText.Visibility = DongleGroup.Visibility = text;
        CompactDongleDivider.Visibility = VisibilityFor(railCompact);
        UpdateBatteryLabel();
    }

    private void OnSidebarClick(object sender, RoutedEventArgs args)
    {
        if (sender is GalaxyNavButton item)
            SelectPage(item);
    }

    private void SelectPage(GalaxyNavButton item)
    {
        if (!item.IsEnabled || item.Tag is not string key)
            return;
        foreach (GalaxyNavButton link in sidebarItems)
            link.IsChecked = link == item;
        if (page == key)
            return;
        if (page == "debug")
            StopDiagnostics();
        page = key;
        SyncInputMonitor();
        if (!busy)
            RenderPage();
        PageScroll.ChangeView(null, 0, null, true);
    }

    private void RefreshSidebarNames()
    {
        AutomationProperties.SetName(PaneToggle, T("切换侧栏"));
        ToolTipService.SetToolTip(PaneToggle, T("切换侧栏"));
        AutomationProperties.SetName(LicenseBack, T("设置"));
        ToolTipService.SetToolTip(LicenseBack, T("设置"));
        foreach (GalaxyNavButton item in sidebarItems)
        {
            string label = Convert.ToString(item.Content) ?? "";
            AutomationProperties.SetName(item, label);
            ToolTipService.SetToolTip(item, label);
        }
    }

    private void OnWorkspaceHeaderSizeChanged(object sender, SizeChangedEventArgs args)
    {
        bool stacked = args.NewSize.Width < 670;
        Grid.SetRow(HeaderActions, stacked ? 1 : 0);
        Grid.SetColumn(HeaderActions, stacked ? 0 : 1);
        Grid.SetColumnSpan(HeaderActions, stacked ? 3 : 1);
        HomeSearch.Width = Math.Clamp(args.NewSize.Width - 54, 0, 236);

        Visibility labels = VisibilityFor(args.NewSize.Width >= 490);
        ReloadLabel.Visibility = ApplyLabel.Visibility = SaveLabel.Visibility = labels;
    }

    private void OnWorkspaceBack(object sender, RoutedEventArgs args)
    {
        if (page == "licenses" && (session is not null || showSettingsStandalone))
        {
            SelectPage(SettingsPage);
            DispatcherQueue.TryEnqueue(() => aboutOverview?.StartBringIntoView());
            return;
        }
        showDongleTutorial = false;
        showGameLibraryStandalone = false;
        if (showSettingsStandalone)
        {
            showSettingsStandalone = false;
            page = "device";
            Notice.IsOpen = false;
        }
        RenderPage();
    }

    private void OnDeviceOverviewSizeChanged(object sender, SizeChangedEventArgs args)
    {
        bool stacked = args.NewSize.Width < 510;
        Grid.SetColumnSpan(DevicePreview, stacked ? 2 : 1);
        Grid.SetRow(DeviceDetails, stacked ? 1 : 0);
        Grid.SetColumn(DeviceDetails, stacked ? 0 : 1);
        Grid.SetColumnSpan(DeviceDetails, stacked ? 2 : 1);
    }

    private void RenderDeviceOverview(ControllerSession current)
    {
        bool edge = current.Device.Model == "DualSense Edge";
        DevicePreview.Child = edge ? ControllerArtwork(true, 250, 234) : CreateHomeControllerPhoto();
        DeviceModel.Text = T("您的DualSense控制器");
        ToolTipService.SetToolTip(DeviceModel, current.Device.Model);
        DeviceConnection.Text = T(current.Kind switch
        {
            ConnectionKind.Usb => "USB 直连",
            ConnectionKind.Dongle => "DS5 Dongle",
            _ => "Windows 蓝牙"
        });
        ToolTipService.SetToolTip(DeviceConnection, T(ConnectionText(current.Kind)));
        DeviceDisconnect.Content = T("断开连接");
        UpdateBatteryLabel();
    }

    private static Canvas CreateHomeControllerPhoto()
    {
        // Keep the original pixels and leave a 20px margin around the photo's visible outline.
        const double width = 1008;
        const double height = 720;
        var preview = new Canvas
        {
            Width = width, Height = height,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) }
        };
        var photo = new Image
        {
            Width = 1600, Height = 900, Stretch = Stretch.Uniform,
            Source = new BitmapImage(new Uri("ms-appx:///Assets/dualsense-home.png"))
        };
        Canvas.SetLeft(photo, -296);
        Canvas.SetTop(photo, -105);
        preview.Children.Add(photo);
        return preview;
    }

    private async void OnDeviceDisconnect(object sender, RoutedEventArgs args) => await DisconnectAsync();

    private void ApplyBackdrop()
    {
        SystemBackdrop = preferences.Acrylic ? new DesktopAcrylicBackdrop() : null;
        ShellBackdrop.Opacity = preferences.Acrylic ? 0.81 : 1;
    }

    private async Task<ContentDialogResult> ShowGalaxyDialogAsync(ContentDialog dialog, bool destructive = false)
    {
        dialog.Style = ResourceStyle("GalaxyDialog");
        dialog.PrimaryButtonStyle = ResourceStyle(destructive ? "GalaxyDanger" : "GalaxyDialogPrimary");
        dialog.SecondaryButtonStyle = ResourceStyle("GalaxyDialogAction");
        dialog.CloseButtonStyle = ResourceStyle("GalaxyDialogAction");
        if (dialog.Content is TextBlock message)
        {
            message.MaxWidth = 322;
            message.FontSize = 14;
        }
        DialogDimmer.Visibility = Visibility.Visible;
        ResetPadInput();
        padDialog = dialog;
        TrackPadInputSource(dialog, true);
        RefreshPadHints();
        try { return await dialog.ShowAsync(); }
        finally
        {
            TrackPadInputSource(dialog, false);
            padDialog = null;
            ResetPadInput();
            RefreshPadHints();
            DialogDimmer.Visibility = Visibility.Collapsed;
        }
    }

    private static void GroupSettingRows(Panel host)
    {
        int index = 0;
        while (index < host.Children.Count)
        {
            var rows = new List<Border>();
            for (int i = index; i < host.Children.Count && host.Children[i] is Border row && row.Tag == SettingRow; i++)
                rows.Add(row);
            if (rows.Count < 2)
            {
                index++;
                continue;
            }

            var stack = new StackPanel();
            foreach (Border row in rows)
            {
                host.Children.RemoveAt(index);
                row.Style = ResourceStyle("GalaxySettingRow");
                if (stack.Children.Count != 0)
                    stack.Children.Add(new Border { Style = ResourceStyle("GalaxyRowDivider") });
                stack.Children.Add(row);
            }
            host.Children.Insert(index++, new Border { Style = ResourceStyle("GalaxyGroup"), Child = stack });
        }
    }
}
