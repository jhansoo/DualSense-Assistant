using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DS5Dongle.Settings;

public sealed partial class MainWindow
{
    private bool showGameLibraryStandalone;
    private bool scanningGames;
    private long lastGameScan;
    private InstalledGame[] installedGames = [];
    private GridView? gameCards;
    private TextBlock? gameStatus;
    private DotLoadingIndicator? gameLoading;
    private TextBox? gameSearch;
    private InfoBar? gameNotice;
    private InfoBar? horizonNotice;
    private bool horizonNoticeDismissed;
    private Button? gameRefresh;
    private string gameFilter = "";
    private readonly Dictionary<uint, Task<Uri?>> gameCoverLookups = new();
    private bool GameLibraryVisible => session is null ? showGameLibraryStandalone : page == "games";

    private void RenderGameLibrary()
    {
        var filters = new Grid { ColumnSpacing = 10 };
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        gameSearch = new TextBox { PlaceholderText = T("搜索游戏"), Text = gameFilter, MinHeight = 38,
            CornerRadius = new CornerRadius(19), Padding = new Thickness(15, 8, 15, 8),
            MinWidth = 140, MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(gameSearch, T("搜索游戏"));
        gameSearch.TextChanged += (_, _) =>
        {
            gameFilter = gameSearch.Text;
            UpdateGames();
        };
        filters.Children.Add(gameSearch);
        gameRefresh = Button("刷新游戏库", async (_, _) => await RefreshGamesAsync(force: true));
        gameRefresh.Style = ResourceStyle("GalaxyToolbarButton");
        Grid.SetColumn(gameRefresh, 1);
        filters.Children.Add(gameRefresh);
        GameActions.Content = filters;
        gameStatus = Secondary("");
        gameLoading = CreateLoadingIndicator(24);
        PageContent.Children.Add(LoadingStatusRow(gameLoading, gameStatus));
        gameNotice = new InfoBar { IsClosable = true, IsOpen = false };
        PageContent.Children.Add(gameNotice);
        horizonNotice = new InfoBar
        {
            Title = T("为极限竞速地平线增强手柄反馈"),
            Message = T("检测到极限竞速地平线 4、5 或 6。推荐查看 FH-DualSense-Enhanced，为游戏添加 DualSense 自适应扳机和触觉反馈。"),
            ActionButton = SourceLink("查看 FH-DualSense-Enhanced", "https://github.com/piereacy/FH-DualSense-Enhanced"),
            IsClosable = true
        };
        horizonNotice.CloseButtonClick += (_, _) => horizonNoticeDismissed = true;
        PageContent.Children.Add(horizonNotice);
        gameCards = new GridView
        {
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ScrollViewer.SetVerticalScrollMode(gameCards, ScrollMode.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(gameCards, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(gameCards, T("已安装游戏"));
        gameCards.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is GridViewItem { Tag: InstalledGame game })
                LaunchGame(game);
        };
        PageContent.Children.Add(gameCards);
        _ = RefreshGamesAsync(force: false);
    }

    private async Task RefreshGamesAsync(bool force)
    {
        if (scanningGames || !force && lastGameScan != 0 && Environment.TickCount64 - lastGameScan < 60_000)
        {
            UpdateGames();
            return;
        }
        scanningGames = true;
        if (force)
            gameCoverLookups.Clear();
        UpdateGames();
        try { installedGames = await Task.Run(GameCatalog.Scan); }
        finally
        {
            if (!windowClosed)
            {
                lastGameScan = Environment.TickCount64;
                scanningGames = false;
                UpdateGames();
            }
        }
    }

    private void UpdateGames()
    {
        if (!GameLibraryVisible || gameRefresh is null || gameCards is null || gameStatus is null)
            return;
        gameRefresh.IsEnabled = !scanningGames;
        if (gameLoading is not null)
            gameLoading.IsActive = scanningGames;
        if (scanningGames)
        {
            gameStatus.Text = T("正在查找已安装的游戏…");
            // Keep existing covers until the scan finishes instead of starting two sets of loaders.
            return;
        }
        if (horizonNotice is not null)
            horizonNotice.IsOpen = !horizonNoticeDismissed && installedGames.Any(game => game.SupportsForzaHorizonEnhanced);
        string query = gameFilter.Trim();
        InstalledGame[] matches = query.Length == 0 ? installedGames : installedGames.Where(game =>
            game.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            T(game.Platform).Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        gameStatus.Text = matches.Length > 0 ? F("{0} 款游戏", matches.Length)
            : T(query.Length > 0 ? "没有符合搜索条件的游戏。" : "未找到支持的已安装游戏。");
        gameCards.Items.Clear();
        foreach (InstalledGame game in matches)
            gameCards.Items.Add(GameCard(game));
        if (usingPad && !padInMenu && page == "games")
        {
            if (padOption is not GridViewItem) padOptionIndex = -1;
            padOption = null;
            QueuePadOptions();
        }
    }

    private GridViewItem GameCard(InstalledGame game)
    {
        var cover = new Grid();
        var placeholder = new RoundedIcon { Drawing = IconDrawing("IconController"), Style = ResourceStyle("GalaxyRowDrawing"),
            Width = 48, Height = 48, Opacity = 0.55 };
        cover.Children.Add(placeholder);
        if (game.Artwork is string artwork && Uri.TryCreate(artwork, UriKind.Absolute, out Uri? imageUri))
        {
            var coverLoading = CreateLoadingIndicator(24);
            coverLoading.HorizontalAlignment = HorizontalAlignment.Center;
            coverLoading.IsActive = true;
            placeholder.Visibility = Visibility.Collapsed;
            var image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
            async Task RevealCoverAsync(bool available)
            {
                await coverLoading.WaitForMinimumAsync();
                if (windowClosed || !coverLoading.IsActive)
                    return;
                coverLoading.IsActive = false;
                if (available)
                    image.Opacity = 1;
                else
                {
                    placeholder.Visibility = Visibility.Visible;
                    image.Visibility = Visibility.Collapsed;
                }
            }
            image.ImageOpened += async (_, _) => await RevealCoverAsync(true);
            bool triedFallback = false;
            bool lookedUpStore = false, triedLauncher = false;
            image.ImageFailed += async (_, _) =>
            {
                if (!triedFallback && Uri.TryCreate(game.FallbackArtwork, UriKind.Absolute, out Uri? fallback))
                {
                    triedFallback = true;
                    image.Source = new BitmapImage(fallback) { DecodePixelHeight = 480 };
                    return;
                }
                if (!lookedUpStore && game.CoverAppId is uint appId)
                {
                    lookedUpStore = true;
                    if (!gameCoverLookups.TryGetValue(appId, out Task<Uri?>? requested))
                        gameCoverLookups.Add(appId, requested = GameCatalog.GetSteamCoverAsync(appId));
                    if (await requested is Uri matched && !windowClosed && GameLibraryVisible && image.IsLoaded)
                    {
                        image.Source = new BitmapImage(matched) { DecodePixelHeight = 480 };
                        return;
                    }
                }
                if (game.Platform == "Battle.net" && !triedLauncher)
                {
                    triedLauncher = true;
                    if (await TryLauncherIconAsync(game.Target, image))
                    {
                        await RevealCoverAsync(true);
                        return;
                    }
                }
                await RevealCoverAsync(false);
            };
            image.Source = new BitmapImage(imageUri) { DecodePixelHeight = 480 };
            cover.Children.Add(image);
            cover.Children.Add(coverLoading);
        }

        var details = new StackPanel { Padding = new Thickness(5, 8, 5, 7), Spacing = 3 };
        details.Children.Add(new TextBlock { Text = game.Name, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis, Height = 42, TextAlignment = TextAlignment.Center,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var platform = Secondary(game.Platform);
        platform.TextAlignment = TextAlignment.Center;
        platform.MaxLines = 1;
        platform.TextTrimming = TextTrimming.CharacterEllipsis;
        details.Children.Add(platform);
        var content = new StackPanel { Width = 138 };
        content.Children.Add(new Border
        {
            Style = ResourceStyle("GameLibraryCard"),
            Child = new Border { Style = ResourceStyle("GameLibraryCover"), Child = cover }
        });
        content.Children.Add(details);
        var item = new GridViewItem
        {
            Content = content,
            Tag = game, Padding = new Thickness(0), Margin = new Thickness(0, 0, 10, 10)
        };
        ToolTipService.SetToolTip(item, game.Name);
        AutomationProperties.SetName(item, F("启动 {0}", game.Name));
        return item;
    }

    private static async Task<bool> TryLauncherIconAsync(string path, Image image)
    {
        try
        {
            var bytes = await Task.Run(() =>
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is null) return null;
                using var bitmap = icon.ToBitmap();
                using var stream = new MemoryStream();
                bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                return stream.ToArray();
            });
            if (bytes is null || !image.IsLoaded) return false;
            using var input = new MemoryStream(bytes).AsRandomAccessStream();
            var source = new BitmapImage();
            await source.SetSourceAsync(input);
            image.Stretch = Stretch.Uniform;
            image.Margin = new Thickness(26);
            image.Source = source;
            return true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or
            System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return false; }
    }

    private void LaunchGame(InstalledGame game)
    {
        if (!GameLibraryVisible || windowClosed)
            return;
        try
        {
            game.Launch();
            if (gameNotice is not null)
                gameNotice.IsOpen = false;
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException)
        {
            if (gameNotice is null)
                return;
            gameNotice.Title = F("无法启动 {0}", game.Name);
            gameNotice.Message = error.Message;
            gameNotice.Severity = InfoBarSeverity.Warning;
            gameNotice.IsOpen = true;
        }
    }
}
