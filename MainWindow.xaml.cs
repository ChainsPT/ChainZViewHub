using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using ChainZViewHub.Controls;
using ChainZViewHub.Models;

namespace ChainZViewHub;

public partial class MainWindow : Window
{
    private const string DropsInventoryUrl = "https://www.twitch.tv/drops/inventory";
    private const string DropsCampaignsUrl = "https://www.twitch.tv/drops/campaigns";

    private static readonly SolidColorBrush PillIdleBg = CreateFrozenBrush(14, 26, 42);
    private static readonly SolidColorBrush PillIdleBorder = CreateFrozenBrush(23, 60, 82);
    private static readonly SolidColorBrush PillIdleFg = CreateFrozenBrush(168, 208, 228);

    private static readonly SolidColorBrush PillActiveBg = CreateFrozenBrush(0, 200, 224);
    private static readonly SolidColorBrush PillActiveBorder = CreateFrozenBrush(92, 242, 255);
    private static readonly SolidColorBrush PillActiveFg = CreateFrozenBrush(3, 16, 24);

    private static readonly SolidColorBrush AmberActiveBg = CreateFrozenBrush(61, 34, 4);
    private static readonly SolidColorBrush AmberActiveBorder = CreateFrozenBrush(255, 145, 0);
    private static readonly SolidColorBrush AmberActiveFg = CreateFrozenBrush(255, 184, 77);

    private static readonly SolidColorBrush LiveGreenBg = CreateFrozenBrush(8, 48, 34);
    private static readonly SolidColorBrush LiveGreenBrush = CreateFrozenBrush(0, 255, 136);
    private static readonly SolidColorBrush OfflineDotBrush = CreateFrozenBrush(50, 74, 92);

    private static readonly SolidColorBrush CyanBrush = CreateFrozenBrush(0, 229, 255);
    private static readonly SolidColorBrush MutedBrush = CreateFrozenBrush(111, 148, 170);
    private static readonly SolidColorBrush TextLightBrush = CreateFrozenBrush(230, 247, 255);

    private HubConfig _config = new();
    private CoreWebView2Environment? _sharedEnv;
    private readonly List<AccountTile> _tiles = new();
    private readonly Dictionary<string, string> _savedPreDropsUrls = new();
    private readonly Dictionary<string, LiveStreamInfo> _liveStreams = new(StringComparer.OrdinalIgnoreCase);
    private readonly TwitchRadarService _radarService = new();
    private readonly DispatcherTimer _telemetryTimer = new();
    private readonly DispatcherTimer _radarTimer = new();

    private AccountTile? _focusedTile;
    private WindowState _lastVisibleState = WindowState.Normal;
    private bool _isSyncing;
    private bool _isRefreshingRadar;
    private bool _newFavHasMod;
    private bool _isExplicitExit;
    private int _totalChestsClaimed;
    private int _totalWatchdogFixes;
    private string? _lastTrackedChannel;
    private int _offlineStreak;

    public MainWindow()
    {
        InitializeComponent();

        _telemetryTimer.Interval = TimeSpan.FromSeconds(3);
        _telemetryTimer.Tick += TelemetryTimer_Tick;

        _radarTimer.Interval = TimeSpan.FromSeconds(60);
        _radarTimer.Tick += async (_, _) => await RefreshRadarAsync(manual: false);

        DropsBtn.ContextMenu = BuildDropsContextMenu();
        RadarBtn.ContextMenu = BuildRadarContextMenu();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _config = ConfigStore.Load();
            ExtensionManager.EnsureExtensionsFolder();
            GlobalUrlBox.Text = _config.DefaultUrl;

            try
            {
                TrayIcon.ForceCreate(enablesEfficiencyMode: false);
            }
            catch
            {
            }

            UpdateAccountCountPills();
            UpdateColumnPills();
            UpdateViewModePills();
            UpdateAutopilotPills();
            UpdateAddFavModVisual();
            UpdateDropsVisual();
            UpdateRadarVisual();
            UpdateTrayMenuText();
            UpdateExtensionsButtonBadge();
            RenderFavoritesBar();
            RenderPresetsBar();

            var envOptions = new CoreWebView2EnvironmentOptions
            {
                AreBrowserExtensionsEnabled = true,
                AdditionalBrowserArguments =
                    "--disable-background-timer-throttling " +
                    "--disable-backgrounding-occluded-windows " +
                    "--disable-renderer-backgrounding " +
                    "--disable-features=CalculateNativeWinOcclusion " +
                    "--autoplay-policy=no-user-gesture-required",
                ScrollBarStyle = CoreWebView2ScrollbarStyle.FluentOverlay
            };

            _sharedEnv = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: ConfigStore.UserDataFolder,
                options: envOptions);

            await SyncActiveAccountsAsync(_config.ActiveAccounts);

            _telemetryTimer.Start();
            TelemetryTimer_Tick(null, EventArgs.Empty);

            ConfigureRadarTimer();
            if (_config.TwitchApi.IsConfigured)
                _ = RefreshRadarAsync(manual: false);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Erro ao inicializar o ChainZViewHub:\n{ex.Message}",
                "ChainZViewHub",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async Task SyncActiveAccountsAsync(int targetCount)
    {
        if (_sharedEnv == null || _isSyncing)
            return;

        targetCount = Math.Clamp(targetCount, ConfigStore.MinAccounts, ConfigStore.MaxAccounts);
        _isSyncing = true;
        AccountCountBar.IsEnabled = false;

        try
        {
            while (_tiles.Count > targetCount)
            {
                var lastTile = _tiles[^1];
                if (_focusedTile == lastTile)
                    _focusedTile = null;

                _tiles.RemoveAt(_tiles.Count - 1);
                AccountsGrid.Children.Remove(lastTile);
                lastTile.DisposeTile();
            }

            UpdateGridLayout();

            var extensionFolders = ExtensionManager.DiscoverExtensions()
                .Select(x => x.FolderPath)
                .ToList();

            while (_tiles.Count < targetCount)
            {
                int slotIndex = _tiles.Count;
                var account = _config.Accounts[slotIndex];

                var tile = new AccountTile(account, slotIndex + 1);
                tile.ConfigChanged += () => ConfigStore.Save(_config);
                tile.FocusRequested += Tile_FocusRequested;
                tile.ChestClaimed += Tile_ChestClaimed;
                tile.WatchdogTriggered += Tile_WatchdogTriggered;

                _tiles.Add(tile);
                AccountsGrid.Children.Add(tile);
                UpdateGridLayout();

                StatusText.Text = $"GRID SYNC // A ligar {account.Name} ({_tiles.Count}/{targetCount})...";
                await tile.InitializeAsync(_sharedEnv, _config, extensionFolders);
            }

            _config.ActiveAccounts = targetCount;
            ConfigStore.Save(_config);

            UpdateAccountCountPills();
            UpdateGridLayout();
            UpdateStatus();
        }
        finally
        {
            _isSyncing = false;
            AccountCountBar.IsEnabled = true;
        }
    }

    // ==================== SYSTEM TRAY ====================

    private void HideToTray()
    {
        if (WindowState != WindowState.Minimized)
            _lastVisibleState = WindowState;

        Hide();
        TrayIcon.ToolTipText = $"ChainZViewHub — {_tiles.Count} contas ativas (Duplo clique para abrir)";
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = _lastVisibleState == WindowState.Minimized ? WindowState.Normal : _lastVisibleState;
        Activate();
        Focus();
    }

    private void UpdateTrayMenuText()
    {
        TrayMinToggleItem.Header = _config.MinimizeToTray
            ? "[ON] Minimizar para a Bandeja"
            : "[OFF] Minimizar para a Bandeja";

        TrayCloseToggleItem.Header = _config.CloseToTray
            ? "[ON] Fechar [X] para a Bandeja"
            : "[OFF] Fechar [X] para a Bandeja";
    }

    private void HideToTrayBtn_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void TrayIcon_DoubleClick(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void TrayShow_Click(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void TrayMinToggle_Click(object sender, RoutedEventArgs e)
    {
        _config.MinimizeToTray = !_config.MinimizeToTray;
        ConfigStore.Save(_config);
        UpdateTrayMenuText();
    }

    private void TrayCloseToggle_Click(object sender, RoutedEventArgs e)
    {
        _config.CloseToTray = !_config.CloseToTray;
        ConfigStore.Save(_config);
        UpdateTrayMenuText();
    }

    private void TrayExit_Click(object sender, RoutedEventArgs e)
    {
        _isExplicitExit = true;
        Close();
    }

    // ==================== EXTENSOES WEBVIEW2 ====================

    private void ExtensionsBtn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ExtensionsWindow(_tiles, SyncExtensionsAcrossAllTilesAsync) { Owner = this };
        dialog.ShowDialog();
        UpdateExtensionsButtonBadge();
    }

    private async Task<(int Folders, int Errors, string? FirstError)> SyncExtensionsAcrossAllTilesAsync()
    {
        var folders = ExtensionManager.DiscoverExtensions()
            .Select(x => x.FolderPath)
            .ToList();

        if (folders.Count == 0)
            return (0, 0, null);

        int totalErrors = 0;
        string? firstError = null;

        foreach (var tile in _tiles)
        {
            var (_, errors, err) = await tile.SyncExtensionsAsync(folders);
            totalErrors += errors;
            firstError ??= err;
        }

        UpdateExtensionsButtonBadge();
        StatusText.Text = totalErrors == 0
            ? $"EXTENSOES // {folders.Count} extensao(oes) sincronizada(s) em {_tiles.Count} contas."
            : $"EXTENSOES // Sincronizado com avisos: {firstError}";

        return (folders.Count, totalErrors, firstError);
    }

    private void UpdateExtensionsButtonBadge()
    {
        int count = ExtensionManager.DiscoverExtensions().Count;
        ExtensionsBtn.Content = count > 0 ? $"EXT ({count})" : "EXT";
    }

    // ==================== RADAR LIVE (TWITCH HELIX) ====================

    private void ConfigureRadarTimer()
    {
        _radarTimer.Stop();
        _radarTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_config.TwitchApi.PollIntervalSeconds, 30, 300));
        if (_config.TwitchApi.IsConfigured)
            _radarTimer.Start();
    }

    private ContextMenu BuildRadarContextMenu()
    {
        var menu = new ContextMenu();

        var refreshNow = new MenuItem { Header = "Atualizar Radar LIVE agora" };
        refreshNow.Click += async (_, _) => await RefreshRadarAsync(manual: true);
        menu.Items.Add(refreshNow);

        var configApi = new MenuItem { Header = "Configurar API Twitch Helix..." };
        configApi.Click += (_, _) => OpenRadarConfigDialog();
        menu.Items.Add(configApi);

        menu.Items.Add(new Separator());

        var nextLive = new MenuItem { Header = "Saltar agora para primeiro favorito LIVE" };
        nextLive.Click += (_, _) => JumpToFirstLiveFavorite();
        menu.Items.Add(nextLive);

        return menu;
    }

    private void OpenRadarConfigDialog()
    {
        var dialog = new RadarConfigWindow(_config.TwitchApi, _radarService) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            ConfigStore.Save(_config);
            ConfigureRadarTimer();

            if (!_config.TwitchApi.IsConfigured)
            {
                _liveStreams.Clear();
                _offlineStreak = 0;
                UpdateRadarVisual();
                RenderFavoritesBar();
                StatusText.Text = "RADAR // Credenciais removidas.";
            }
            else
            {
                UpdateRadarVisual();
                _ = RefreshRadarAsync(manual: true);
            }
        }
    }

    private async void RadarBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_config.TwitchApi.IsConfigured)
        {
            OpenRadarConfigDialog();
            return;
        }

        await RefreshRadarAsync(manual: true);
    }

    private void AutoSwapBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_config.TwitchApi.IsConfigured)
        {
            OpenRadarConfigDialog();
            return;
        }

        _config.TwitchApi.AutoSwitchOnOffline = !_config.TwitchApi.AutoSwitchOnOffline;
        _offlineStreak = 0;
        ConfigStore.Save(_config);
        UpdateRadarVisual();
        StatusText.Text = _config.TwitchApi.AutoSwitchOnOffline
            ? "AUTO-SWAP // Ativo: muda para o proximo favorito LIVE se o canal atual ficar offline."
            : "AUTO-SWAP // Desativado.";
    }

    private async Task RefreshRadarAsync(bool manual)
    {
        if (_isRefreshingRadar || !_config.TwitchApi.IsConfigured)
            return;

        _isRefreshingRadar = true;
        if (manual)
            RadarBtn.Content = "RADAR: ...";

        try
        {
            var loginsToCheck = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var fav in _config.Favorites)
            {
                if (TwitchUrlHelper.TryExtractTwitchInfo(fav.Url, out var favChannel, out _, out bool isTwitch)
                    && isTwitch && !string.IsNullOrEmpty(favChannel))
                {
                    loginsToCheck.Add(favChannel);
                }
            }

            string? currentPrimaryChannel = null;
            if (_tiles.Count > 0 &&
                TwitchUrlHelper.TryExtractTwitchInfo(_tiles[0].CurrentUrl, out var activeChan, out _, out bool activeIsTwitch) &&
                activeIsTwitch && !string.IsNullOrEmpty(activeChan))
            {
                currentPrimaryChannel = activeChan;
                loginsToCheck.Add(activeChan);
            }

            var (ok, streams, error) = await _radarService.FetchLiveStreamsAsync(_config.TwitchApi, loginsToCheck);
            ConfigStore.Save(_config);

            if (!ok)
            {
                RadarBtn.Content = "RADAR: ERRO";
                RadarBtn.BorderBrush = AmberActiveBorder;
                RadarBtn.Foreground = AmberActiveFg;
                if (manual)
                    StatusText.Text = $"RADAR // Falha na consulta Helix: {error}";
                return;
            }

            _liveStreams.Clear();
            foreach (var kv in streams)
                _liveStreams[kv.Key] = kv.Value;

            UpdateRadarVisual();
            RenderFavoritesBar();

            if (manual)
            {
                int liveFavs = CountLiveFavorites();
                StatusText.Text = $"RADAR // Atualizado: {liveFavs} de {_config.Favorites.Count} favorito(s) em direto.";
            }

            EvaluateAutoSwap(currentPrimaryChannel);
        }
        finally
        {
            _isRefreshingRadar = false;
        }
    }

    private void EvaluateAutoSwap(string? currentPrimaryChannel)
    {
        if (!_config.TwitchApi.AutoSwitchOnOffline ||
            _savedPreDropsUrls.Count > 0 ||
            string.IsNullOrEmpty(currentPrimaryChannel))
        {
            _offlineStreak = 0;
            return;
        }

        if (!string.Equals(_lastTrackedChannel, currentPrimaryChannel, StringComparison.OrdinalIgnoreCase))
        {
            _lastTrackedChannel = currentPrimaryChannel;
            _offlineStreak = 0;
        }

        if (_liveStreams.ContainsKey(currentPrimaryChannel))
        {
            _offlineStreak = 0;
            return;
        }

        _offlineStreak++;
        if (_offlineStreak < 2)
            return;

        var nextLive = FindFirstLiveFavorite(excludeLogin: currentPrimaryChannel);
        if (nextLive == null)
            return;

        _offlineStreak = 0;
        TwitchUrlHelper.TryExtractTwitchInfo(nextLive.Url, out var nextLogin, out _, out _);
        _lastTrackedChannel = nextLogin;

        OpenChannelInAll(nextLive.Url, allowMod: nextLive.HasMod, overrideMode: null);
        StatusText.Text = $"AUTO-SWAP // '{currentPrimaryChannel}' ficou offline -> a mudar para '{nextLive.Name}' (LIVE)";
    }

    private void JumpToFirstLiveFavorite()
    {
        var nextLive = FindFirstLiveFavorite(excludeLogin: null);
        if (nextLive == null)
        {
            StatusText.Text = "RADAR // Nenhum favorito em direto neste momento.";
            return;
        }

        OpenChannelInAll(nextLive.Url, allowMod: nextLive.HasMod, overrideMode: null);
        StatusText.Text = $"RADAR // A abrir favorito LIVE '{nextLive.Name}'.";
    }

    private FavoriteChannel? FindFirstLiveFavorite(string? excludeLogin)
    {
        foreach (var fav in _config.Favorites)
        {
            if (TwitchUrlHelper.TryExtractTwitchInfo(fav.Url, out var login, out _, out bool isTwitch)
                && isTwitch && !string.IsNullOrEmpty(login)
                && _liveStreams.ContainsKey(login)
                && !string.Equals(login, excludeLogin, StringComparison.OrdinalIgnoreCase))
            {
                return fav;
            }
        }

        return null;
    }

    private int CountLiveFavorites()
    {
        int live = 0;
        foreach (var fav in _config.Favorites)
        {
            if (TwitchUrlHelper.TryExtractTwitchInfo(fav.Url, out var login, out _, out bool isTwitch)
                && isTwitch && !string.IsNullOrEmpty(login)
                && _liveStreams.ContainsKey(login))
            {
                live++;
            }
        }

        return live;
    }

    private void UpdateRadarVisual()
    {
        if (!_config.TwitchApi.IsConfigured)
        {
            RadarBtn.Content = "RADAR: CONFIG";
            RadarBtn.Background = PillIdleBg;
            RadarBtn.BorderBrush = PillIdleBorder;
            RadarBtn.Foreground = PillIdleFg;
        }
        else
        {
            int liveCount = CountLiveFavorites();
            RadarBtn.Content = liveCount > 0 ? $"RADAR: {liveCount} LIVE" : "RADAR: 0 LIVE";
            RadarBtn.Background = liveCount > 0 ? LiveGreenBg : PillIdleBg;
            RadarBtn.BorderBrush = liveCount > 0 ? LiveGreenBrush : CyanBrush;
            RadarBtn.Foreground = liveCount > 0 ? LiveGreenBrush : CyanBrush;
        }

        bool autoSwapOn = _config.TwitchApi.IsConfigured && _config.TwitchApi.AutoSwitchOnOffline;
        SetToggleStyle(AutoSwapBtn, autoSwapOn, useAmber: true);
    }

    // ==================== PRESETS / WORKSPACES ====================

    private void RenderPresetsBar()
    {
        PresetsPanel.Children.Clear();

        if (_config.Presets.Count == 0)
        {
            PresetsPanel.Children.Add(new TextBlock
            {
                Text = "Clica em + GUARDAR para gravar o layout e contas atuais num Preset.",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = MutedBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            return;
        }

        var chipStyle = (Style)FindResource("TronFavChipStyle");

        foreach (var preset in _config.Presets)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            panel.Children.Add(new TextBlock
            {
                Text = preset.Name,
                Foreground = TextLightBrush,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            });

            panel.Children.Add(new TextBlock
            {
                Text = $" [{preset.ActiveAccounts}C]",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                Foreground = CyanBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            var btn = new Button
            {
                Style = chipStyle,
                Height = 22,
                Content = panel,
                ToolTip = BuildPresetTooltip(preset)
            };

            btn.Click += async (_, _) => await ApplyPresetAsync(preset);
            btn.ContextMenu = BuildPresetContextMenu(preset);

            PresetsPanel.Children.Add(btn);
        }
    }

    private static string BuildPresetTooltip(PresetProfile p)
    {
        var urlsNote = p.AccountUrls.Count > 0
            ? $"{p.AccountUrls.Count} URL(s) guardados"
            : "Mantem os canais abertos atualmente";

        return $"{p.Name}\n" +
               $"Contas: {p.ActiveAccounts}  |  Grelha: {p.ColumnsMode}  |  Vista: {p.ViewMode}\n" +
               $"Eco: {(p.EcoMode ? "ON" : "OFF")}  |  Watchdog: {(p.WatchdogEnabled ? "ON" : "OFF")}  |  Auto-Bau: {(p.AutoChestEnabled ? "ON" : "OFF")}  |  UI Limpa: {(p.CleanSecondaryUi ? "ON" : "OFF")}\n" +
               $"{urlsNote} (Botao direito para atualizar ou remover)";
    }

    private ContextMenu BuildPresetContextMenu(PresetProfile preset)
    {
        var menu = new ContextMenu();

        var apply = new MenuItem { Header = $"Aplicar '{preset.Name}'" };
        apply.Click += async (_, _) => await ApplyPresetAsync(preset);
        menu.Items.Add(apply);

        var overwrite = new MenuItem { Header = "Atualizar com o estado atual (inclui URLs)" };
        overwrite.Click += (_, _) =>
        {
            CaptureCurrentStateIntoPreset(preset, includeUrls: true);
            ConfigStore.Save(_config);
            RenderPresetsBar();
            StatusText.Text = $"PRESET // '{preset.Name}' atualizado com o estado atual.";
        };
        menu.Items.Add(overwrite);

        var overwriteLayout = new MenuItem { Header = "Atualizar so layout e opcoes (sem URLs)" };
        overwriteLayout.Click += (_, _) =>
        {
            CaptureCurrentStateIntoPreset(preset, includeUrls: false);
            ConfigStore.Save(_config);
            RenderPresetsBar();
            StatusText.Text = $"PRESET // '{preset.Name}' atualizado (apenas layout/opcoes).";
        };
        menu.Items.Add(overwriteLayout);

        menu.Items.Add(new Separator());

        var delete = new MenuItem
        {
            Header = $"Remover Preset '{preset.Name}'",
            Foreground = CreateFrozenBrush(255, 130, 155)
        };
        delete.Click += (_, _) =>
        {
            _config.Presets.Remove(preset);
            ConfigStore.Save(_config);
            RenderPresetsBar();
            StatusText.Text = $"PRESET // '{preset.Name}' removido.";
        };
        menu.Items.Add(delete);

        return menu;
    }

    private void SavePresetBtn_Click(object sender, RoutedEventArgs e)
    {
        var suggested = $"Preset {_config.Presets.Count + 1} ({_tiles.Count}C)";
        var dialog = new PresetNameWindow(suggested) { Owner = this };

        if (dialog.ShowDialog() != true)
            return;

        var existing = _config.Presets.FirstOrDefault(p =>
            string.Equals(p.Name, dialog.PresetName, StringComparison.OrdinalIgnoreCase));

        var preset = existing ?? new PresetProfile { Name = dialog.PresetName };
        CaptureCurrentStateIntoPreset(preset, dialog.IncludeUrls);

        if (existing == null)
            _config.Presets.Add(preset);

        ConfigStore.Save(_config);
        RenderPresetsBar();
        StatusText.Text = $"PRESET // '{preset.Name}' guardado.";
    }

    private void CaptureCurrentStateIntoPreset(PresetProfile preset, bool includeUrls)
    {
        preset.ActiveAccounts = Math.Clamp(_tiles.Count, ConfigStore.MinAccounts, ConfigStore.MaxAccounts);
        preset.ColumnsMode = _config.ColumnsMode;
        preset.ViewMode = _config.ViewMode;
        preset.EcoMode = _config.EcoMode;
        preset.WatchdogEnabled = _config.WatchdogEnabled;
        preset.AutoChestEnabled = _config.AutoChestEnabled;
        preset.CleanSecondaryUi = _config.CleanSecondaryUi;

        preset.AccountUrls = includeUrls
            ? _tiles.Select(t => t.CurrentUrl).ToList()
            : new List<string>();

        preset.AccountMuted = _tiles.Select(t => t.Config.IsMuted).ToList();
    }

    private async Task ApplyPresetAsync(PresetProfile preset)
    {
        if (_isSyncing)
            return;

        _focusedTile = null;
        _savedPreDropsUrls.Clear();
        UpdateDropsVisual();

        _config.ColumnsMode = preset.ColumnsMode;
        _config.ViewMode = preset.ViewMode;
        _config.EcoMode = preset.EcoMode;
        _config.WatchdogEnabled = preset.WatchdogEnabled;
        _config.AutoChestEnabled = preset.AutoChestEnabled;
        _config.CleanSecondaryUi = preset.CleanSecondaryUi;

        int targetAccounts = Math.Clamp(preset.ActiveAccounts, ConfigStore.MinAccounts, ConfigStore.MaxAccounts);

        for (int i = 0; i < targetAccounts && i < _config.Accounts.Count; i++)
        {
            if (i < preset.AccountUrls.Count && !string.IsNullOrWhiteSpace(preset.AccountUrls[i]))
                _config.Accounts[i].LastUrl = preset.AccountUrls[i];

            if (i < preset.AccountMuted.Count)
                _config.Accounts[i].IsMuted = preset.AccountMuted[i];
        }

        int existingBeforeSync = _tiles.Count;
        await SyncActiveAccountsAsync(targetAccounts);

        int existingToUpdate = Math.Min(existingBeforeSync, _tiles.Count);
        for (int i = 0; i < existingToUpdate; i++)
        {
            if (i < preset.AccountMuted.Count)
                _tiles[i].SetMuted(preset.AccountMuted[i]);

            await _tiles[i].ApplyAutopilotAsync(_config, applyToCurrentDocument: true);

            if (i < preset.AccountUrls.Count && !string.IsNullOrWhiteSpace(preset.AccountUrls[i]))
                _tiles[i].Navigate(preset.AccountUrls[i]);
        }

        UpdateColumnPills();
        UpdateViewModePills();
        UpdateAutopilotPills();
        UpdateGridLayout();
        ConfigStore.Save(_config);

        StatusText.Text = $"PRESET // '{preset.Name}' aplicado ({targetAccounts} contas).";
    }

    // ==================== AUTOPILOT & DROPS ====================

    private void Tile_ChestClaimed(AccountTile tile)
    {
        _totalChestsClaimed++;
        UpdateAutopilotTelemetry();
        StatusText.Text = $"AUTO-BAU // Bonus recolhido em '{tile.Config.Name}' (Total: {_totalChestsClaimed})";
    }

    private void Tile_WatchdogTriggered(AccountTile tile, string reason)
    {
        _totalWatchdogFixes++;
        UpdateAutopilotTelemetry();
        StatusText.Text = $"WATCHDOG // '{tile.Config.Name}' recuperada automaticamente ({reason})";
    }

    private async Task ApplyAutopilotToAllTilesAsync()
    {
        foreach (var tile in _tiles)
            await tile.ApplyAutopilotAsync(_config, applyToCurrentDocument: true);
    }

    private ContextMenu BuildDropsContextMenu()
    {
        var menu = new ContextMenu();

        var invAll = new MenuItem { Header = "Inventario Drops (Todas as contas)" };
        invAll.Click += (_, _) => OpenDropsInAll();
        menu.Items.Add(invAll);

        var invC1 = new MenuItem { Header = "Inventario Drops (So Conta 1)" };
        invC1.Click += (_, _) =>
        {
            if (_tiles.Count > 0)
            {
                SaveCurrentUrlIfNeeded(_tiles[0]);
                _tiles[0].Navigate(DropsInventoryUrl);
                UpdateDropsVisual();
                StatusText.Text = "DROPS // Inventario aberto na Conta 1.";
            }
        };
        menu.Items.Add(invC1);

        var campaignsC1 = new MenuItem { Header = "Campanhas Ativas (So Conta 1)" };
        campaignsC1.Click += (_, _) =>
        {
            if (_tiles.Count > 0)
            {
                SaveCurrentUrlIfNeeded(_tiles[0]);
                _tiles[0].Navigate(DropsCampaignsUrl);
                UpdateDropsVisual();
                StatusText.Text = "DROPS // Campanhas abertas na Conta 1.";
            }
        };
        menu.Items.Add(campaignsC1);

        menu.Items.Add(new Separator());

        var restore = new MenuItem { Header = "Voltar as Streams anteriores" };
        restore.Click += (_, _) => RestorePreDropsStreams();
        menu.Items.Add(restore);

        return menu;
    }

    private void SaveCurrentUrlIfNeeded(AccountTile tile)
    {
        var current = tile.CurrentUrl;
        if (!string.IsNullOrWhiteSpace(current) &&
            !current.Contains("/drops/", StringComparison.OrdinalIgnoreCase))
        {
            _savedPreDropsUrls[tile.Config.ProfileId] = current;
        }
    }

    private void OpenDropsInAll()
    {
        foreach (var tile in _tiles)
        {
            SaveCurrentUrlIfNeeded(tile);
            tile.Navigate(DropsInventoryUrl);
        }

        UpdateDropsVisual();
        StatusText.Text = "DROPS // Inventario aberto em todas as contas (clica novamente para voltar as streams).";
    }

    private void RestorePreDropsStreams()
    {
        if (_savedPreDropsUrls.Count == 0)
        {
            StatusText.Text = "DROPS // Nenhuma stream anterior guardada.";
            return;
        }

        foreach (var tile in _tiles)
        {
            if (_savedPreDropsUrls.TryGetValue(tile.Config.ProfileId, out var prevUrl))
                tile.Navigate(prevUrl);
        }

        _savedPreDropsUrls.Clear();
        UpdateDropsVisual();
        UpdateStatus();
    }

    private void DropsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_savedPreDropsUrls.Count > 0)
            RestorePreDropsStreams();
        else
            OpenDropsInAll();
    }

    // ==================== FAVORITOS ====================

    private void RenderFavoritesBar()
    {
        FavoritesPanel.Children.Clear();

        if (_config.Favorites.Count == 0)
        {
            FavoritesPanel.Children.Add(new TextBlock
            {
                Text = "Escreve o nome de um canal acima e clica em + FAV (clique direito no favorito para opcoes)",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = MutedBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            return;
        }

        var favStyle = (Style)FindResource("TronFavChipStyle");
        bool radarActive = _config.TwitchApi.IsConfigured;

        var orderedFavorites = _config.Favorites
            .Select((fav, idx) =>
            {
                TwitchUrlHelper.TryExtractTwitchInfo(fav.Url, out var login, out _, out bool isTwitch);
                LiveStreamInfo? liveInfo = (isTwitch && !string.IsNullOrEmpty(login) && _liveStreams.TryGetValue(login, out var info))
                    ? info
                    : null;
                return (fav, idx, liveInfo);
            })
            .OrderByDescending(x => x.liveInfo != null)
            .ThenBy(x => x.idx)
            .ToList();

        foreach (var (fav, _, liveInfo) in orderedFavorites)
        {
            bool isLive = liveInfo != null;

            var contentPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            SolidColorBrush dotBrush;
            if (isLive)
                dotBrush = LiveGreenBrush;
            else if (radarActive)
                dotBrush = OfflineDotBrush;
            else
                dotBrush = fav.HasMod ? AmberActiveBorder : CyanBrush;

            contentPanel.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = dotBrush,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            contentPanel.Children.Add(new TextBlock
            {
                Text = fav.Name,
                Foreground = (!radarActive || isLive) ? TextLightBrush : MutedBrush,
                FontWeight = isLive ? FontWeights.Bold : FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });

            if (isLive && liveInfo != null)
            {
                contentPanel.Children.Add(new TextBlock
                {
                    Text = $" {liveInfo.CompactViewers}",
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = LiveGreenBrush,
                    Margin = new Thickness(3, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            if (fav.HasMod)
            {
                contentPanel.Children.Add(new Border
                {
                    Background = AmberActiveBg,
                    BorderBrush = AmberActiveBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(2),
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "MOD",
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                        Foreground = AmberActiveFg
                    }
                });
            }

            string tooltip;
            if (isLive && liveInfo != null)
            {
                string game = string.IsNullOrWhiteSpace(liveInfo.GameName) ? "Sem categoria" : liveInfo.GameName;
                string uptime = string.IsNullOrEmpty(liveInfo.UptimeText) ? "" : $"  |  {liveInfo.UptimeText}";
                tooltip = $"LIVE // {liveInfo.UserName} ({liveInfo.ViewerCount:N0} viewers{uptime})\n" +
                          $"Jogo: {game}\n" +
                          $"{liveInfo.Title}";
            }
            else if (radarActive)
            {
                tooltip = $"{fav.Name} (Offline) — Clique para abrir | Botao direito: opcoes";
            }
            else
            {
                tooltip = fav.HasMod
                    ? $"{fav.Name} (Canal com Mod) — Clique: abrir conforme VISTA MOD | Botao direito: opcoes"
                    : $"{fav.Name} — Clique: abrir em todas | Botao direito: marcar Mod ou remover";
            }

            var btn = new Button
            {
                Style = favStyle,
                Content = contentPanel,
                Background = isLive ? LiveGreenBg : CreateFrozenBrush(11, 22, 36),
                BorderBrush = isLive
                    ? LiveGreenBrush
                    : (fav.HasMod ? AmberActiveBorder : PillIdleBorder),
                ToolTip = tooltip
            };

            btn.Click += (_, _) => OpenChannelInAll(fav.Url, allowMod: fav.HasMod, overrideMode: null);
            btn.ContextMenu = BuildFavoriteContextMenu(fav);

            FavoritesPanel.Children.Add(btn);
        }
    }

    private ContextMenu BuildFavoriteContextMenu(FavoriteChannel fav)
    {
        var menu = new ContextMenu();

        var openNormal = new MenuItem { Header = $"Abrir '{fav.Name}' em Normal (todas)" };
        openNormal.Click += (_, _) => OpenChannelInAll(fav.Url, allowMod: false, overrideMode: "Normal");
        menu.Items.Add(openNormal);

        var openModC1 = new MenuItem { Header = $"Abrir '{fav.Name}' — Conta 1 em MOD + resto Normal" };
        openModC1.Click += (_, _) => OpenChannelInAll(fav.Url, allowMod: true, overrideMode: "ModFirst");
        menu.Items.Add(openModC1);

        var openModAll = new MenuItem { Header = $"Abrir '{fav.Name}' em MOD (todas)" };
        openModAll.Click += (_, _) => OpenChannelInAll(fav.Url, allowMod: true, overrideMode: "ModAll");
        menu.Items.Add(openModAll);

        menu.Items.Add(new Separator());

        var toggleMod = new MenuItem
        {
            Header = fav.HasMod ? "Desmarcar como canal com Mod" : "Marcar como canal com Mod (MOD)"
        };
        toggleMod.Click += (_, _) =>
        {
            fav.HasMod = !fav.HasMod;
            ConfigStore.Save(_config);
            RenderFavoritesBar();
            StatusText.Text = fav.HasMod
                ? $"FAVORITO // '{fav.Name}' marcado com permissao de Moderador."
                : $"FAVORITO // '{fav.Name}' definido como canal normal.";
        };
        menu.Items.Add(toggleMod);

        var removeItem = new MenuItem
        {
            Header = $"Remover '{fav.Name}' dos favoritos",
            Foreground = CreateFrozenBrush(255, 130, 155)
        };
        removeItem.Click += (_, _) =>
        {
            _config.Favorites.Remove(fav);
            ConfigStore.Save(_config);
            UpdateRadarVisual();
            RenderFavoritesBar();
            UpdateStatus();
        };
        menu.Items.Add(removeItem);

        return menu;
    }

    private void AddFavorite_Click(object sender, RoutedEventArgs e)
    {
        var raw = GlobalUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            StatusText.Text = "FAVORITOS // Escreve um nome de canal ou cola um URL na barra acima.";
            return;
        }

        TwitchUrlHelper.TryExtractTwitchInfo(raw, out _, out bool urlWasMod, out _);

        var canonicalUrl = TwitchUrlHelper.ToNormalUrl(raw);
        var displayName = TwitchUrlHelper.GetSuggestedFavoriteName(canonicalUrl);
        bool hasMod = _newFavHasMod || urlWasMod;

        var existing = _config.Favorites.FirstOrDefault(f =>
            string.Equals(f.Url, canonicalUrl, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f.Name, displayName, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            existing.HasMod = hasMod;
            existing.Url = canonicalUrl;
            StatusText.Text = $"FAVORITOS // '{existing.Name}' atualizado ({(existing.HasMod ? "MOD" : "NORMAL")}).";
        }
        else
        {
            _config.Favorites.Add(new FavoriteChannel
            {
                Name = displayName,
                Url = canonicalUrl,
                HasMod = hasMod
            });
            StatusText.Text = $"FAVORITOS // '{displayName}' adicionado ({(hasMod ? "MOD" : "NORMAL")}).";
        }

        ConfigStore.Save(_config);
        RenderFavoritesBar();

        if (_config.TwitchApi.IsConfigured)
            _ = RefreshRadarAsync(manual: false);
    }

    private void AddFavModToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _newFavHasMod = !_newFavHasMod;
        UpdateAddFavModVisual();
    }

    private void OpenChannelInAll(string rawUrl, bool allowMod, string? overrideMode)
    {
        var normalized = TwitchUrlHelper.NormalizeInput(rawUrl);
        if (string.IsNullOrEmpty(normalized))
            return;

        _savedPreDropsUrls.Clear();
        _offlineStreak = 0;
        UpdateDropsVisual();

        string mode = overrideMode ?? _config.ViewMode;
        string canonicalNormal = TwitchUrlHelper.ToNormalUrl(normalized);

        GlobalUrlBox.Text = canonicalNormal;
        _config.DefaultUrl = canonicalNormal;

        for (int i = 0; i < _tiles.Count; i++)
        {
            bool useMod = allowMod && mode switch
            {
                "ModFirst" => i == 0,
                "ModAll" => true,
                _ => false
            };

            _tiles[i].NavigateWithMode(canonicalNormal, useMod);
        }

        ConfigStore.Save(_config);
        UpdateStatus();
    }

    private void ViewModeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string newMode)
            return;

        _config.ViewMode = newMode;
        ConfigStore.Save(_config);
        UpdateViewModePills();

        for (int i = 0; i < _tiles.Count; i++)
        {
            var current = _tiles[i].CurrentUrl;
            if (!TwitchUrlHelper.TryExtractTwitchInfo(current, out var channel, out bool isModNow, out bool isTwitch)
                || !isTwitch || string.IsNullOrEmpty(channel))
            {
                continue;
            }

            var matchingFav = _config.Favorites.FirstOrDefault(f =>
                string.Equals(f.Name, channel, StringComparison.OrdinalIgnoreCase));

            bool channelCanMod = matchingFav == null || matchingFav.HasMod;

            bool wantMod = newMode switch
            {
                "ModFirst" => i == 0 && channelCanMod,
                "ModAll" => channelCanMod,
                _ => false
            };

            if (wantMod != isModNow)
                _tiles[i].NavigateWithMode(current, wantMod);
        }

        UpdateStatus();
    }

    private void HorizontalScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv)
        {
            if (e.Delta < 0)
                sv.LineRight();
            else
                sv.LineLeft();

            e.Handled = true;
        }
    }

    private void Tile_FocusRequested(AccountTile tile)
    {
        _focusedTile = _focusedTile == tile ? null : tile;
        UpdateGridLayout();
        UpdateStatus();
    }

    private void UpdateGridLayout()
    {
        AccountsGrid.RowDefinitions.Clear();
        AccountsGrid.ColumnDefinitions.Clear();

        int count = _tiles.Count;
        if (count == 0)
            return;

        if (_focusedTile != null && _tiles.Contains(_focusedTile) && count > 1)
        {
            AccountsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3.6, GridUnitType.Star) });
            AccountsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int sideCount = count - 1;
            for (int r = 0; r < sideCount; r++)
                AccountsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid.SetColumn(_focusedTile, 0);
            Grid.SetRow(_focusedTile, 0);
            Grid.SetColumnSpan(_focusedTile, 1);
            Grid.SetRowSpan(_focusedTile, sideCount);
            _focusedTile.SetFocusedVisual(true);

            int sideRow = 0;
            foreach (var tile in _tiles)
            {
                if (tile == _focusedTile)
                    continue;

                Grid.SetColumn(tile, 1);
                Grid.SetRow(tile, sideRow++);
                Grid.SetColumnSpan(tile, 1);
                Grid.SetRowSpan(tile, 1);
                tile.SetFocusedVisual(false);
            }

            return;
        }

        int cols = GetGridColumns(count);
        int rows = (int)Math.Ceiling(count / (double)cols);

        for (int c = 0; c < cols; c++)
            AccountsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (int r = 0; r < rows; r++)
            AccountsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < count; i++)
        {
            var tile = _tiles[i];
            Grid.SetRow(tile, i / cols);
            Grid.SetColumn(tile, i % cols);
            Grid.SetRowSpan(tile, 1);
            Grid.SetColumnSpan(tile, 1);
            tile.SetFocusedVisual(false);
        }
    }

    private int GetGridColumns(int count)
    {
        if (int.TryParse(_config.ColumnsMode, out int fixedCols) && fixedCols >= 1)
            return Math.Min(fixedCols, count);

        return count switch
        {
            <= 4 => 2,
            <= 6 => 3,
            <= 8 => 4,
            _ => 5
        };
    }

    private async void AccountCountBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int newCount))
            await SyncActiveAccountsAsync(newCount);
    }

    private void ColumnsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn)
            return;

        _focusedTile = null;
        _config.ColumnsMode = btn.Tag?.ToString() ?? "Auto";
        ConfigStore.Save(_config);

        UpdateColumnPills();
        UpdateGridLayout();
        UpdateStatus();
    }

    private async void EcoBtn_Click(object sender, RoutedEventArgs e)
    {
        _config.EcoMode = !_config.EcoMode;
        ConfigStore.Save(_config);
        UpdateAutopilotPills();
        await ApplyAutopilotToAllTilesAsync();
        UpdateStatus();
    }

    private async void WatchdogBtn_Click(object sender, RoutedEventArgs e)
    {
        _config.WatchdogEnabled = !_config.WatchdogEnabled;
        ConfigStore.Save(_config);
        UpdateAutopilotPills();
        await ApplyAutopilotToAllTilesAsync();
        UpdateStatus();
    }

    private async void AutoChestBtn_Click(object sender, RoutedEventArgs e)
    {
        _config.AutoChestEnabled = !_config.AutoChestEnabled;
        ConfigStore.Save(_config);
        UpdateAutopilotPills();
        await ApplyAutopilotToAllTilesAsync();
        UpdateStatus();
    }

    private async void CleanUiBtn_Click(object sender, RoutedEventArgs e)
    {
        _config.CleanSecondaryUi = !_config.CleanSecondaryUi;
        ConfigStore.Save(_config);
        UpdateAutopilotPills();
        await ApplyAutopilotToAllTilesAsync();
        UpdateStatus();
    }

    private void OpenInAll_Click(object sender, RoutedEventArgs e) => OpenGlobalUrl();

    private void GlobalUrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OpenGlobalUrl();
            Keyboard.ClearFocus();
        }
    }

    private void OpenGlobalUrl()
    {
        var raw = GlobalUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(raw))
            return;

        TwitchUrlHelper.TryExtractTwitchInfo(raw, out var channel, out bool explicitModUrl, out _);

        var matchingFav = string.IsNullOrEmpty(channel)
            ? null
            : _config.Favorites.FirstOrDefault(f =>
                string.Equals(f.Name, channel, StringComparison.OrdinalIgnoreCase));

        bool allowMod = explicitModUrl || matchingFav == null || matchingFav.HasMod;
        OpenChannelInAll(raw, allowMod: allowMod, overrideMode: null);
    }

    private void SoloFirst_Click(object sender, RoutedEventArgs e)
    {
        for (int i = 0; i < _tiles.Count; i++)
            _tiles[i].SetMuted(i != 0);
    }

    private void MuteAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var tile in _tiles)
            tile.SetMuted(true);
    }

    private void ReloadAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var tile in _tiles)
            tile.Reload();
    }

    private void OpenProfilesFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", ConfigStore.BaseFolder) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private async void TelemetryTimer_Tick(object? sender, EventArgs e)
    {
        if (_sharedEnv == null)
            return;

        int[] webViewPids;
        try
        {
            webViewPids = _sharedEnv.GetProcessInfos().Select(p => p.ProcessId).Distinct().ToArray();
        }
        catch
        {
            return;
        }

        var (totalMb, procCount) = await Task.Run(() =>
        {
            long bytes = 0;
            int active = 1;

            try
            {
                using var self = Process.GetCurrentProcess();
                bytes += self.WorkingSet64;
            }
            catch
            {
            }

            foreach (int pid in webViewPids)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    bytes += proc.WorkingSet64;
                    active++;
                }
                catch
                {
                }
            }

            return (bytes / (1024L * 1024L), active);
        });

        TelemetryRamText.Text = $"RAM: {totalMb:N0} MB  |  {procCount} PROC";
    }

    private void UpdateAccountCountPills()
    {
        foreach (var child in AccountCountBar.Children)
        {
            if (child is Button btn && int.TryParse(btn.Tag?.ToString(), out int val))
            {
                bool active = val == _config.ActiveAccounts;
                btn.Background = active ? PillActiveBg : PillIdleBg;
                btn.BorderBrush = active ? PillActiveBorder : PillIdleBorder;
                btn.Foreground = active ? PillActiveFg : PillIdleFg;
            }
        }
    }

    private void UpdateColumnPills()
    {
        foreach (var child in ColumnsBar.Children)
        {
            if (child is Button btn && btn.Tag is string tag)
            {
                bool active = string.Equals(tag, _config.ColumnsMode, StringComparison.OrdinalIgnoreCase);
                btn.Background = active ? PillActiveBg : PillIdleBg;
                btn.BorderBrush = active ? PillActiveBorder : PillIdleBorder;
                btn.Foreground = active ? PillActiveFg : PillIdleFg;
            }
        }
    }

    private void UpdateViewModePills()
    {
        foreach (var child in ViewModeBar.Children)
        {
            if (child is Button btn && btn.Tag is string tag)
            {
                bool active = string.Equals(tag, _config.ViewMode, StringComparison.OrdinalIgnoreCase);
                bool isModMode = tag != "Normal";

                if (active && isModMode)
                {
                    btn.Background = AmberActiveBg;
                    btn.BorderBrush = AmberActiveBorder;
                    btn.Foreground = AmberActiveFg;
                }
                else if (active)
                {
                    btn.Background = PillActiveBg;
                    btn.BorderBrush = PillActiveBorder;
                    btn.Foreground = PillActiveFg;
                }
                else
                {
                    btn.Background = PillIdleBg;
                    btn.BorderBrush = PillIdleBorder;
                    btn.Foreground = PillIdleFg;
                }
            }
        }
    }

    private void UpdateAutopilotPills()
    {
        SetToggleStyle(EcoBtn, _config.EcoMode, useAmber: true);
        SetToggleStyle(WatchdogBtn, _config.WatchdogEnabled, useAmber: false);
        SetToggleStyle(AutoChestBtn, _config.AutoChestEnabled, useAmber: true);
        SetToggleStyle(CleanUiBtn, _config.CleanSecondaryUi, useAmber: false);
    }

    private static void SetToggleStyle(Button btn, bool active, bool useAmber)
    {
        if (active && useAmber)
        {
            btn.Background = AmberActiveBg;
            btn.BorderBrush = AmberActiveBorder;
            btn.Foreground = AmberActiveFg;
        }
        else if (active)
        {
            btn.Background = PillActiveBg;
            btn.BorderBrush = PillActiveBorder;
            btn.Foreground = PillActiveFg;
        }
        else
        {
            btn.Background = PillIdleBg;
            btn.BorderBrush = PillIdleBorder;
            btn.Foreground = PillIdleFg;
        }
    }

    private void UpdateAddFavModVisual()
    {
        AddFavModToggleBtn.Content = _newFavHasMod ? "TENHO MOD: ON" : "TENHO MOD: OFF";
        SetToggleStyle(AddFavModToggleBtn, _newFavHasMod, useAmber: true);
    }

    private void UpdateDropsVisual()
    {
        bool inDrops = _savedPreDropsUrls.Count > 0;
        DropsBtn.Content = inDrops ? "VOLTAR STREAMS" : "DROPS";
        SetToggleStyle(DropsBtn, inDrops, useAmber: false);
        if (!inDrops)
            DropsBtn.BorderBrush = CyanBrush;
    }

    private void UpdateAutopilotTelemetry()
    {
        TelemetryAutopilotText.Text = $"BAUS: {_totalChestsClaimed}  |  FIX: {_totalWatchdogFixes}";
    }

    private void UpdateStatus()
    {
        string viewState = _config.ViewMode switch
        {
            "ModFirst" => "MOD C1",
            "ModAll" => "MOD TODAS",
            _ => "NORMAL"
        };

        var activeModules = new List<string>();
        if (_config.EcoMode) activeModules.Add("ECO");
        if (_config.WatchdogEnabled) activeModules.Add("WATCHDOG");
        if (_config.AutoChestEnabled) activeModules.Add("AUTO-BAU");
        if (_config.CleanSecondaryUi) activeModules.Add("UI LIMPA");
        if (_config.TwitchApi.IsConfigured && _config.TwitchApi.AutoSwitchOnOffline) activeModules.Add("AUTO-SWAP");

        string modulesText = activeModules.Count > 0 ? string.Join("+", activeModules) : "MANUAL";
        string focusState = _focusedTile != null ? $"  |  FOCO: {_focusedTile.Config.Name}" : string.Empty;

        StatusText.Text = $"GRID ONLINE  |  {_tiles.Count}/10 CONTAS  |  {viewState}  |  {modulesText}{focusState}";
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_config.MinimizeToTray)
            HideToTray();
        else
            WindowState = WindowState.Minimized;
    }

    private void MaximizeBtn_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            if (_config.MinimizeToTray)
                HideToTray();
            return;
        }

        _lastVisibleState = WindowState;
        bool maximized = WindowState == WindowState.Maximized;
        RootFrame.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaximizePath.Data = Geometry.Parse(maximized
            ? "M2,4 H8 V10 H2 Z M4,4 V2 H10 V8 H8"
            : "M1,1 H9 V9 H1 Z");
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isExplicitExit && _config.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _telemetryTimer.Stop();
        _radarTimer.Stop();
        ConfigStore.Save(_config);

        foreach (var tile in _tiles)
            tile.DisposeTile();

        TrayIcon.Dispose();
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
