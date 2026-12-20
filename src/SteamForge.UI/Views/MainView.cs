using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core;
using SteamForge.Core.Models;
using SteamForge.Core.Utils;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

public sealed record NavItem(int Id, string Label, string ShortLabel, string Subtitle, string IconData);

public sealed class MainView : UserControl
{
    public const int TabDashboard = 0;
    public const int TabCards = 1;
    public const int TabHourBoost = 2;
    public const int TabAchievements = 3;
    public const int TabAsf = 4;
    public const int TabMatcher = 5;
    public const int TabWishlist = 6;
    public const int TabPlugins = 7;
    public const int TabRemote = 8;
    public const int TabBroadcast = 9;
    public const int TabDrops = 10;
    public const int TabLogs = 11;
    public const int TabSettings = 12;
    public const int TabToolsHub = 99;

    public static readonly NavItem[] AllNav =
    [
        new(TabDashboard, "Özet", "Özet", "Durum, botlar ve hızlı işlemler", UiIcons.Dashboard),
        new(TabCards, "Kartlar", "Kartlar", "ASF / Idle Master kart düşürme", UiIcons.Cards),
        new(TabHourBoost, "Saat Kas", "Saat", "32 oyuna kadar eşzamanlı saat kasma", UiIcons.Clock),
        new(TabWishlist, "İstek Listesi", "İstek", "İndirim, kur çevirisi ve alarm", UiIcons.Heart),
        new(TabMatcher, "1:1 Takas", "Takas", "Botlar, ZeroTier & MatchHub eşleştirici", UiIcons.Swap),
        new(TabAchievements, "Başarımlar", "Başarım", "SAM tarzı başarım & istatistik", UiIcons.Trophy),
        new(TabAsf, "Botlar & ASF", "ASF", "Çoklu bot, konsol, 2FA, BGR", UiIcons.Bot),
        new(TabPlugins, "Eklentiler", "Eklenti", "Dinamik C# eklenti (.dll) yöneticisi", UiIcons.Plugin),
        new(TabRemote, "Uzak Ağ", "Uzak Ağ", "Raspberry Pi, LAN, ZeroTier & VPN", UiIcons.Network),
        new(TabBroadcast, "Yayın İzle", "Yayın", "Düşük veri Steam yayını takipçisi", UiIcons.Tv),
        new(TabDrops, "Droplar", "Droplar", "Twitch & Kick (bilgilendirme)", UiIcons.Gift),
        new(TabLogs, "Günlük", "Günlük", "Canlı bağlantı ve işlem kayıtları", UiIcons.Terminal),
        new(TabSettings, "Ayarlar", "Ayarlar", "Gelişmiş bot, bildirim ve hesap", UiIcons.Settings),
    ];

    private static readonly int[] CompactPrimary = [TabDashboard, TabCards, TabHourBoost, TabWishlist];

    private readonly AppUiState _state;
    private readonly Grid _root = new() { Background = Palette.Brush(Palette.Bg) };
    private readonly ContentControl _shellHost = new();
    private readonly Border _toastHost;
    private readonly TextBlock _toastText = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private TextBlock? _activeBarTimer;
    private bool _isCompact;
    private string _lastRenderSignature = "";

    public Action<string>? WindowTitleChanged { get; set; }

    public MainView(AppUiState state)
    {
        _state = state;
        _toastHost = new Border
        {
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16, 0, 16, 76),
            Padding = new Thickness(16, 10),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            MaxWidth = 520,
            Child = _toastText,
        };
        _root.Children.Add(_shellHost);
        _root.Children.Add(_toastHost);
        Content = _root;

        SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < 780;
            if (compact != _isCompact)
            {
                _isCompact = compact;
                if (!compact && _state.SelectedTab == TabToolsHub) _state.SelectedTab = TabAsf;
                Render(force: true);
            }
        };

        _state.Changed += () => Render(force: false);
        _state.FastTick += OnFastTick;
        Render(force: true);
    }

    private void OnFastTick()
    {
        var st = _state.ActiveBot.Idler.Status;
        if (_activeBarTimer is not null && st.IsActive)
        {
            _activeBarTimer.Text = st.IsPaused
                ? "Duraklatıldı"
                : Formatters.FormatDurationSeconds(st.ElapsedSeconds);
        }
        UpdateWindowTitle();
        // Refresh active timer inside views if they registered a live tick hook via Tag.
        if (_shellHost.Tag is Action tick) tick();
    }

    private void UpdateWindowTitle()
    {
        var st = _state.ActiveBot.Idler.Status;
        if (!st.IsActive)
        {
            WindowTitleChanged?.Invoke(AppInfo.Name);
            return;
        }
        var mode = st.Mode == IdlingMode.CardFarm ? "Kartlar" : "Saat Kas";
        var suffix = st.IsPaused ? "Duraklatıldı" : Formatters.FormatDurationSeconds(st.ElapsedSeconds);
        WindowTitleChanged?.Invoke($"{AppInfo.Name} — {mode} ({suffix})");
    }

    private void Render(bool force)
    {
        UpdateToast();
        UpdateWindowTitle();

        var bot = _state.ActiveBot;
        var sig = BuildSignature(bot);
        if (!force && sig == _lastRenderSignature) return;
        _lastRenderSignature = sig;
        _activeBarTimer = null;
        _shellHost.Tag = null;

        if (!bot.Session.AuthState.IsSignedIn)
        {
            _shellHost.Content = BuildLoggedOutShell();
            return;
        }

        _state.OfflineToolTab = -1;
        _shellHost.Content = _isCompact ? BuildCompactShell() : BuildWideShell();
    }

    private string BuildSignature(Core.Steam.BotInstance bot)
    {
        var a = bot.Session.AuthState;
        var st = bot.Idler.Status;
        var ipc = _state.Container.IpcServer.State;
        var bc = _state.Container.BroadcastWatcher.Status;
        return $"{_isCompact}|{_state.SelectedTab}|{_state.OfflineToolTab}|{_state.AsfSubTab}|{_state.MatcherSubTab}|{_state.AchSubTab}|{_state.AchFilter}|{_state.RevealHiddenAch}" +
               $"|{bot.Id}|{a.Stage}|{a.Message}|{a.QrChallengeUrl}|{bot.Session.ConnectionState}|{bot.Session.HasSavedSession}|{bot.Session.Wallet.BalanceCents}" +
               $"|{st.Mode}|{st.IsPaused}|{st.PauseReason}|{st.Games.Count}|{st.Stats.Phase}|{st.Stats.TotalCardsRemaining}|{st.Stats.SessionCardsDropped}" +
               $"|{bot.Idler.Badges.Count}|{bot.Idler.IsLoadingBadges}|{bot.Idler.OwnedGames.Count}|{bot.Idler.IsLoadingGames}" +
               $"|{bot.Authenticator is not null}|{bot.Bgr.Snapshot().Count}|{bot.Bgr.IsRunning}|{bot.CachedInventory.Count}" +
               $"|{_state.Container.BotManager.AllBots.Count}|{_state.Container.CommandProcessor.History.Count}" +
               $"|{_state.Confirmations.Count}|{_state.TradeOffers.Count}|{_state.BoosterPacks.Count}|{_state.IsLoadingExtras}" +
               $"|{_state.Container.TradeMatcher.LastPlans.Count}|{_state.IsMatching}|{_state.MatcherStatus}" +
               $"|{_state.Achievements?.AppId}|{_state.IsLoadingAchievements}|{_state.AchievementsError}|{_state.PendingAch.Count(kv => kv.Value)}" +
               $"|{_state.Container.PrimarySettingsStore.WishlistItems.Count}|{_state.WishlistLastUpdatedMs}|{_state.IsLoadingWishlist}|{_state.WishlistFilter}|{_state.WishlistSearch}" +
               $"|{_state.Container.PrimarySettingsStore.Current.StoreCountryCode}|{_state.Container.PrimarySettingsStore.Current.DisplayCurrency}" +
               $"|{_state.Container.PluginHost.ListPlugins().Count}|{_state.Container.PluginHost.ListPlugins().Count(p => p.IsLoaded)}|{_state.IsReloadingPlugins}" +
               $"|{ipc.IsRunning}|{ipc.Port}|{ipc.Error}|{_state.LocalAddresses.Count}|{_state.DiscoveredNodes.Count}|{_state.IsScanningLan}|{_state.Container.PrimarySettingsStore.RemoteNodes.Count}|{_state.RemoteSnapshots.Count}|{_state.EditingRemoteNode?.Id}|{_state.EditingRemoteSettings is not null}|{_state.LastGeneratedIpcPassword}|{_state.RemoteLastReplies.Values.Sum(v => v.Length)}|{_state.RemoteExpandedLogs.Count}" +
               $"|{bc.IsWatching}|{bc.StateText}|{bc.HeartbeatsSent}|{bc.BytesDownloaded}|{_state.LiveBroadcasts.Count}|{_state.IsLoadingBroadcasts}" +
               $"|{_state.DropCampaigns.Count}|{_state.IsLoadingDrops}|{_state.DropsPlatformFilter}|{_state.DropsOwnedOnly}|{_state.DropsSearch}" +
               $"|{_state.LogFilter}|{_state.Container.LogBuffer.Snapshot().Count}|{_state.BadgeSearch}|{_state.GameSearch}|{_state.HourBoostSort}|{bot.SettingsStore.SelectedHourBoostIds.Count}|{bot.SettingsStore.ExcludedCardIds.Count}|{bot.SettingsStore.PriorityQueueIds.Count}";
    }

    private void UpdateToast()
    {
        if (string.IsNullOrWhiteSpace(_state.ToastMessage))
        {
            _toastHost.IsVisible = false;
            return;
        }
        _toastHost.IsVisible = true;
        _toastHost.Background = Palette.Brush(_state.IsToastError ? Palette.ErrorBg : Palette.SurfaceHighlight);
        _toastHost.BorderBrush = Palette.Brush(_state.IsToastError ? Palette.Error : Palette.Accent);
        _toastText.Foreground = Palette.Brush(_state.IsToastError ? Palette.Error : Palette.Text);
        _toastText.Text = _state.ToastMessage;
    }

    private Control BuildLoggedOutShell()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var top = new StackPanel { Spacing = 6, Margin = new Thickness(12, 10, 12, 4) };

        if (_state.OfflineToolTab is TabRemote or TabDrops or TabWishlist or TabPlugins or TabLogs)
        {
            var title = AllNav.FirstOrDefault(n => n.Id == _state.OfflineToolTab)?.Label ?? "Araç";
            var bar = BuildSubTopBar($"{title} — Girişe Dön", () => { _state.OfflineToolTab = -1; Render(true); });
            Grid.SetRow(bar, 0);
            var body = BuildTabContent(_state.OfflineToolTab);
            Grid.SetRow(body, 1);
            grid.Children.Add(bar);
            grid.Children.Add(body);
            return grid;
        }

        var bots = _state.Container.BotManager.Summaries;
        if (bots.Count > 1)
        {
            var botRow = Ui.Wrap(6, 6);
            foreach (var b in bots)
            {
                botRow.Children.Add(Ui.Chip(b.IsLoggedIn ? $"{b.Name} • Bağlı" : b.Name, b.Id == _state.ActiveBot.Id, () => _state.SelectBot(b.Id)));
            }
            top.Children.Add(botRow);
        }

        top.Children.Add(Ui.Wrap(6, 6,
            Ui.Chip("Uzak Ağ / RPi", false, () => { _state.OfflineToolTab = TabRemote; Render(true); }),
            Ui.Chip("Droplar", false, () => { _state.OfflineToolTab = TabDrops; Render(true); }),
            Ui.Chip("İstek Listesi", false, () => { _state.OfflineToolTab = TabWishlist; Render(true); }),
            Ui.Chip("Eklentiler", false, () => { _state.OfflineToolTab = TabPlugins; Render(true); }),
            Ui.Chip("Günlük", false, () => { _state.OfflineToolTab = TabLogs; Render(true); })));

        Grid.SetRow(top, 0);
        var login = LoginView.Build(_state);
        Grid.SetRow(login, 1);
        grid.Children.Add(top);
        grid.Children.Add(login);
        return grid;
    }

    private Control BuildWideShell()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("196,*") };

        var rail = new Border
        {
            Background = Palette.Brush(Palette.Surface),
            BorderBrush = Palette.Brush(Palette.Border),
            BorderThickness = new Thickness(0, 0, 1, 0),
        };
        var railGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };

        var bots = _state.Container.BotManager.Summaries;
        var header = new Border
        {
            Padding = new Thickness(14, 14, 14, 10),
            Child = Ui.Row(10, VerticalAlignment.Center,
                new Border
                {
                    Width = 36, Height = 36,
                    CornerRadius = new CornerRadius(10),
                    Background = Palette.Brush(Palette.AccentBg),
                    Child = Ui.Icon(UiIcons.Gamepad, Palette.Accent, 20),
                },
                Ui.Col(1,
                    Ui.Body(AppInfo.Name, size: 15, weight: FontWeight.Bold, wrap: false),
                    Ui.Muted(bots.Count > 1 ? $"Bot: {_state.ActiveBot.Name}" : $"v{AppInfo.Version}", 11, wrap: false))),
        };
        Grid.SetRow(header, 0);

        var navList = new StackPanel { Spacing = 3, Margin = new Thickness(8, 0, 8, 8) };
        foreach (var item in AllNav)
        {
            var selected = _state.SelectedTab == item.Id;
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Palette.Brush(selected ? Palette.AccentBg : Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 8),
                Content = Ui.Row(10, VerticalAlignment.Center,
                    Ui.Icon(item.IconData, selected ? Palette.Accent : Palette.TextSecondary, 17),
                    Ui.Body(item.Label, selected ? Palette.Accent : Palette.Text, 13, wrap: false, weight: selected ? FontWeight.SemiBold : FontWeight.Normal)),
            };
            btn.Click += (_, _) => SelectTab(item.Id);
            navList.Children.Add(btn);
        }
        var navScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = navList,
        };
        Grid.SetRow(navScroll, 1);

        var conn = _state.ActiveBot.Session.ConnectionState;
        var footer = new Border
        {
            Padding = new Thickness(12, 8),
            BorderBrush = Palette.Brush(Palette.Border),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = Ui.Row(6, VerticalAlignment.Center,
                Ui.Pill(
                    conn == ConnectionState.Connected ? "Bağlı" : conn == ConnectionState.Reconnecting ? "Yeniden..." : "Kopuk",
                    conn == ConnectionState.Connected ? Palette.Success : conn == ConnectionState.Reconnecting ? Palette.Warning : Palette.Error,
                    conn == ConnectionState.Connected ? Palette.SuccessBg : conn == ConnectionState.Reconnecting ? Palette.WarningBg : Palette.ErrorBg),
                Ui.Muted(_state.Container.IpcServer.State.IsRunning ? $"IPC:{_state.Container.IpcServer.State.Port}" : "", 11, wrap: false)),
        };
        Grid.SetRow(footer, 2);

        railGrid.Children.Add(header);
        railGrid.Children.Add(navScroll);
        railGrid.Children.Add(footer);
        rail.Child = railGrid;
        Grid.SetColumn(rail, 0);

        var mainArea = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var contentWrap = new Border
        {
            MaxWidth = 1080,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = BuildTabContent(_state.SelectedTab),
        };
        Grid.SetRow(contentWrap, 0);
        mainArea.Children.Add(contentWrap);

        if (_state.SelectedTab != TabDashboard && _state.ActiveBot.Idler.Status.IsActive)
        {
            var bar = BuildCompactActiveBar();
            Grid.SetRow(bar, 1);
            mainArea.Children.Add(bar);
        }
        Grid.SetColumn(mainArea, 1);

        grid.Children.Add(rail);
        grid.Children.Add(mainArea);
        return grid;
    }

    private Control BuildCompactShell()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto") };

        if (_state.SelectedTab != TabToolsHub && !CompactPrimary.Contains(_state.SelectedTab))
        {
            var title = AllNav.FirstOrDefault(n => n.Id == _state.SelectedTab)?.Label ?? "Araçlar";
            var top = BuildSubTopBar(title, () => SelectTab(TabToolsHub));
            Grid.SetRow(top, 0);
            grid.Children.Add(top);
        }

        var content = _state.SelectedTab == TabToolsHub ? BuildToolsHub() : BuildTabContent(_state.SelectedTab);
        Grid.SetRow(content, 1);
        grid.Children.Add(content);

        if (_state.SelectedTab != TabDashboard && _state.ActiveBot.Idler.Status.IsActive)
        {
            var bar = BuildCompactActiveBar();
            Grid.SetRow(bar, 2);
            grid.Children.Add(bar);
        }

        var bottomGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*") };
        for (var i = 0; i < CompactPrimary.Length; i++)
        {
            var tabId = CompactPrimary[i];
            var nav = AllNav.First(n => n.Id == tabId);
            var selected = _state.SelectedTab == tabId;
            var btn = BuildBottomBtn(nav.ShortLabel, nav.IconData, selected, () => SelectTab(tabId));
            Grid.SetColumn(btn, i);
            bottomGrid.Children.Add(btn);
        }
        var inTools = _state.SelectedTab == TabToolsHub || !CompactPrimary.Contains(_state.SelectedTab);
        var toolsBtn = BuildBottomBtn("Araçlar", UiIcons.Apps, inTools, () => SelectTab(TabToolsHub));
        Grid.SetColumn(toolsBtn, 4);
        bottomGrid.Children.Add(toolsBtn);

        var bottom = new Border
        {
            Background = Palette.Brush(Palette.Surface),
            BorderBrush = Palette.Brush(Palette.Border),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(4, 4, 4, 6),
            Child = bottomGrid,
        };
        Grid.SetRow(bottom, 3);
        grid.Children.Add(bottom);
        return grid;
    }

    private static Button BuildBottomBtn(string label, string icon, bool selected, Action onClick)
    {
        var b = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Palette.Brush(selected ? Palette.AccentBg : Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(2, 6),
            Content = Ui.Col(2,
                Ui.Icon(icon, selected ? Palette.Accent : Palette.TextSecondary, 18),
                new TextBlock
                {
                    Text = label,
                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = Palette.Brush(selected ? Palette.Accent : Palette.TextSecondary),
                }),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Border BuildSubTopBar(string title, Action onBack)
    {
        var backBtn = new Button
        {
            Background = Palette.Brush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8),
            Content = Ui.Icon(UiIcons.Back, Palette.Text, 19),
        };
        backBtn.Click += (_, _) => onBack();
        return new Border
        {
            Background = Palette.Brush(Palette.Surface),
            BorderBrush = Palette.Brush(Palette.Border),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(6, 4),
            Child = Ui.Row(6, VerticalAlignment.Center, backBtn, Ui.Body(title, size: 15, weight: FontWeight.SemiBold, wrap: false)),
        };
    }

    private Border BuildCompactActiveBar()
    {
        var st = _state.ActiveBot.Idler.Status;
        var mode = st.Mode == IdlingMode.CardFarm ? "Kartlar" : "Saat Kas";
        var summary = st.Games.Count > 0 ? st.Games[0].Name + (st.Games.Count > 1 ? $" +{st.Games.Count - 1}" : "") : (st.CustomTitle ?? "Aktif");
        _activeBarTimer = Ui.Mono(st.IsPaused ? "Duraklatıldı" : Formatters.FormatDurationSeconds(st.ElapsedSeconds), Palette.Accent, 12);
        return new Border
        {
            Background = Palette.Brush(Palette.SurfaceElevated),
            BorderBrush = Palette.Brush(Palette.Border),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 8),
            Child = Ui.SplitRow(
                Ui.Col(1, Ui.Body($"{mode}: {summary}", size: 12, weight: FontWeight.SemiBold, wrap: false), _activeBarTimer),
                Ui.Row(6, VerticalAlignment.Center,
                    Ui.SecondaryBtn(st.IsPaused ? "Devam" : "Duraklat", () =>
                    {
                        var idler = _state.ActiveBot.Idler;
                        _ = idler.Status.IsPaused ? idler.ResumeIdlingAsync() : idler.PauseIdlingAsync();
                    }),
                    Ui.DangerBtn("Durdur", () => _ = _state.ActiveBot.Idler.StopIdlingAsync()))),
        };
    }

    private Control BuildToolsHub()
    {
        var col = Ui.Col(10, Ui.Title("Araçlar", 20));
        var bots = _state.Container.BotManager.Summaries;
        if (bots.Count > 1)
        {
            var row = Ui.Wrap(6, 6);
            foreach (var b in bots)
                row.Children.Add(Ui.Chip(b.IsLoggedIn ? $"{b.Name} • Bağlı" : b.Name, b.Id == _state.ActiveBot.Id, () => _state.SelectBot(b.Id)));
            col.Children.Add(row);
        }
        var tools = AllNav.Where(n => !CompactPrimary.Contains(n.Id)).ToArray();
        for (var i = 0; i < tools.Length; i += 2)
        {
            var rowGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10 };
            for (var j = 0; j < 2 && i + j < tools.Length; j++)
            {
                var item = tools[i + j];
                var btn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = Palette.Brush(Palette.Surface),
                    BorderBrush = Palette.Brush(Palette.Border),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(14),
                    Content = Ui.Col(6,
                        Ui.Icon(item.IconData, Palette.Accent, 22),
                        Ui.Body(item.Label, size: 14, weight: FontWeight.SemiBold, wrap: false),
                        Ui.Muted(item.Subtitle, 11)),
                };
                btn.Click += (_, _) => SelectTab(item.Id);
                Grid.SetColumn(btn, j);
                rowGrid.Children.Add(btn);
            }
            col.Children.Add(rowGrid);
        }
        return Ui.ScrollPage(col);
    }

    private Control BuildTabContent(int tab) => tab switch
    {
        TabDashboard => CoreViews.BuildDashboard(_state, SelectTab, t => _shellHost.Tag = t),
        TabCards => CoreViews.BuildCardFarm(_state, t => _shellHost.Tag = t),
        TabHourBoost => CoreViews.BuildHourBoost(_state),
        TabAchievements => SteamToolsViews.BuildAchievements(_state),
        TabAsf => AsfAndMatcherViews.BuildAsfHub(_state, t => _shellHost.Tag = t),
        TabMatcher => AsfAndMatcherViews.BuildTradeMatcher(_state),
        TabWishlist => SteamToolsViews.BuildWishlist(_state),
        TabPlugins => AsfAndMatcherViews.BuildPlugins(_state),
        TabRemote => SteamToolsViews.BuildRemoteControl(_state),
        TabBroadcast => MediaAndSystemViews.BuildBroadcast(_state, t => _shellHost.Tag = t),
        TabDrops => MediaAndSystemViews.BuildDrops(_state),
        TabLogs => MediaAndSystemViews.BuildLogs(_state),
        TabSettings => MediaAndSystemViews.BuildSettings(_state),
        _ => CoreViews.BuildDashboard(_state, SelectTab, t => _shellHost.Tag = t),
    };

    private void SelectTab(int tab)
    {
        _state.SelectedTab = tab;
        Render(force: true);
    }
}
