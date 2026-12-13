using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using ChainZViewHub.Models;

namespace ChainZViewHub.Controls;

public partial class AccountTile : UserControl
{
    private static readonly SolidColorBrush BorderIdleBrush = CreateFrozenBrush(23, 60, 82);
    private static readonly SolidColorBrush BorderFocusBrush = CreateFrozenBrush(0, 229, 255);
    private static readonly SolidColorBrush DotLoadingBrush = CreateFrozenBrush(255, 145, 0);
    private static readonly SolidColorBrush DotOnlineBrush = CreateFrozenBrush(0, 229, 255);
    private static readonly SolidColorBrush BtnIdleBg = CreateFrozenBrush(14, 26, 42);
    private static readonly SolidColorBrush BtnAudioOnBg = CreateFrozenBrush(8, 66, 76);
    private static readonly SolidColorBrush BtnFocusOnBg = CreateFrozenBrush(0, 184, 212);
    private static readonly SolidColorBrush BtnModOnBg = CreateFrozenBrush(61, 34, 4);
    private static readonly SolidColorBrush BtnModOnBorder = CreateFrozenBrush(255, 145, 0);
    private static readonly SolidColorBrush BtnModOnFg = CreateFrozenBrush(255, 184, 77);
    private static readonly SolidColorBrush TextLightBrush = CreateFrozenBrush(230, 247, 255);
    private static readonly SolidColorBrush TextDarkBrush = CreateFrozenBrush(3, 16, 24);

    private bool _disposed;
    private string? _autopilotScriptId;
    private DateTime _lastWatchdogReloadUtc = DateTime.MinValue;

    public AccountConfig Config { get; }
    public int SlotNumber { get; }
    public CoreWebView2Profile? Profile => _disposed ? null : Browser.CoreWebView2?.Profile;

    public string CurrentUrl =>
        Browser.CoreWebView2?.Source is { Length: > 0 } src && src != "about:blank"
            ? src
            : Config.LastUrl;

    public event Action? ConfigChanged;
    public event Action<AccountTile>? FocusRequested;
    public event Action<AccountTile>? ChestClaimed;
    public event Action<AccountTile, string>? WatchdogTriggered;

    public AccountTile(AccountConfig config, int slotNumber)
    {
        InitializeComponent();
        Config = config;
        SlotNumber = slotNumber;

        SlotIndexText.Text = $"{slotNumber:D2}";
        NameBox.Text = config.Name;
        UrlBox.Text = config.LastUrl;
        UpdateMuteVisual();
        UpdateModVisual(config.LastUrl);
    }

    public async Task InitializeAsync(
        CoreWebView2Environment sharedEnv,
        HubConfig hubConfig,
        IReadOnlyList<string> extensionFolders)
    {
        if (_disposed)
            return;

        var controllerOptions = sharedEnv.CreateCoreWebView2ControllerOptions();
        controllerOptions.ProfileName = Config.ProfileId;
        controllerOptions.IsInPrivateModeEnabled = false;
        controllerOptions.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 5, 8, 13);

        await Browser.EnsureCoreWebView2Async(sharedEnv, controllerOptions);

        if (_disposed || Browser.CoreWebView2 == null)
            return;

        var core = Browser.CoreWebView2;

        core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
        core.Profile.IsGeneralAutofillEnabled = false;
        core.Profile.IsPasswordAutosaveEnabled = false;

        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.Settings.IsPinchZoomEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsWebMessageEnabled = true;

        core.IsMuted = Config.IsMuted;
        core.WebMessageReceived += Core_WebMessageReceived;

        core.NewWindowRequested += (_, e) =>
        {
            if (!e.IsUserInitiated)
                e.Handled = true;
        };

        core.NavigationStarting += (_, _) =>
        {
            if (!_disposed)
                StatusDot.Fill = DotLoadingBrush;
        };

        core.NavigationCompleted += (_, _) =>
        {
            if (!_disposed)
                StatusDot.Fill = DotOnlineBrush;
        };

        core.SourceChanged += (_, _) =>
        {
            if (_disposed)
                return;

            var currentUrl = core.Source;
            if (!string.IsNullOrWhiteSpace(currentUrl) && currentUrl != "about:blank")
            {
                UrlBox.Text = currentUrl;
                Config.LastUrl = currentUrl;
                UpdateModVisual(currentUrl);
                ConfigChanged?.Invoke();
            }
        };

        if (extensionFolders.Count > 0)
            await SyncExtensionsAsync(extensionFolders);

        await ApplyAutopilotAsync(hubConfig, applyToCurrentDocument: false);
        Navigate(Config.LastUrl);
    }

    public async Task<(int Loaded, int Errors, string? FirstError)> SyncExtensionsAsync(IEnumerable<string> extensionFolders)
    {
        if (_disposed || Browser.CoreWebView2 == null)
            return (0, 0, null);

        int loaded = 0;
        int errors = 0;
        string? firstError = null;

        foreach (var folder in extensionFolders)
        {
            try
            {
                await Browser.CoreWebView2.Profile.AddBrowserExtensionAsync(folder);
                loaded++;
            }
            catch (Exception ex)
            {
                errors++;
                firstError ??= ex.Message;
            }
        }

        return (loaded, errors, firstError);
    }

    public async Task SetExtensionEnabledByIdAsync(string extensionId, bool enabled)
    {
        if (_disposed || Browser.CoreWebView2 == null)
            return;

        try
        {
            var extensions = await Browser.CoreWebView2.Profile.GetBrowserExtensionsAsync();
            var match = extensions.FirstOrDefault(e => string.Equals(e.Id, extensionId, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                await match.EnableAsync(enabled);
        }
        catch
        {
        }
    }

    public async Task RemoveExtensionByIdAsync(string extensionId)
    {
        if (_disposed || Browser.CoreWebView2 == null)
            return;

        try
        {
            var extensions = await Browser.CoreWebView2.Profile.GetBrowserExtensionsAsync();
            var match = extensions.FirstOrDefault(e => string.Equals(e.Id, extensionId, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                await match.RemoveAsync();
        }
        catch
        {
        }
    }

    public async Task ApplyAutopilotAsync(HubConfig hubConfig, bool applyToCurrentDocument = true)
    {
        if (_disposed || Browser.CoreWebView2 == null)
            return;

        var core = Browser.CoreWebView2;

        core.MemoryUsageTargetLevel = hubConfig.EcoMode
            ? CoreWebView2MemoryUsageTargetLevel.Low
            : CoreWebView2MemoryUsageTargetLevel.Normal;

        var settings = new AutopilotSettings(
            Eco: hubConfig.EcoMode,
            Watchdog: hubConfig.WatchdogEnabled,
            AutoChest: hubConfig.AutoChestEnabled,
            CleanSecondaryUi: hubConfig.CleanSecondaryUi,
            IsPrimary: SlotNumber == 1);

        if (_autopilotScriptId != null)
        {
            try
            {
                core.RemoveScriptToExecuteOnDocumentCreated(_autopilotScriptId);
            }
            catch
            {
            }

            _autopilotScriptId = null;
        }

        _autopilotScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
            AutopilotScript.BuildDocumentScript(settings));

        if (applyToCurrentDocument && !_disposed && Browser.CoreWebView2 != null)
        {
            try
            {
                await core.ExecuteScriptAsync(AutopilotScript.BuildApplyConfigCall(settings));
            }
            catch
            {
            }
        }
    }

    private void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed)
            return;

        string message;
        try
        {
            message = e.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        if (message == "chest:claimed")
        {
            ChestClaimed?.Invoke(this);
            return;
        }

        if (message.StartsWith("watchdog:", StringComparison.Ordinal))
        {
            var now = DateTime.UtcNow;
            if ((now - _lastWatchdogReloadUtc).TotalSeconds < 30)
                return;

            _lastWatchdogReloadUtc = now;

            string reason = message.StartsWith("watchdog:error:", StringComparison.Ordinal)
                ? $"Erro #{message["watchdog:error:".Length..]}"
                : "Stream congelada";

            StatusDot.Fill = DotLoadingBrush;
            Browser.CoreWebView2?.Reload();
            WatchdogTriggered?.Invoke(this, reason);
        }
    }

    public void SetFocusedVisual(bool focused)
    {
        TileFrame.BorderBrush = focused ? BorderFocusBrush : BorderIdleBrush;
        TileFrame.BorderThickness = focused ? new Thickness(1.5) : new Thickness(1);
        FocusBtn.Background = focused ? BtnFocusOnBg : BtnIdleBg;
        FocusBtn.Foreground = focused ? TextDarkBrush : TextLightBrush;
        FocusBtn.Content = focused ? "GRELHA" : "FOCO";
    }

    public void Navigate(string rawUrl)
    {
        if (_disposed)
            return;

        var url = TwitchUrlHelper.NormalizeInput(rawUrl);
        if (string.IsNullOrWhiteSpace(url))
            return;

        UrlBox.Text = url;
        Config.LastUrl = url;
        UpdateModVisual(url);
        Browser.CoreWebView2?.Navigate(url);
        ConfigChanged?.Invoke();
    }

    public void NavigateWithMode(string rawUrl, bool modView)
    {
        var target = modView
            ? TwitchUrlHelper.ToModUrl(rawUrl)
            : TwitchUrlHelper.ToNormalUrl(rawUrl);

        Navigate(target);
    }

    public void ToggleModView()
    {
        if (_disposed)
            return;

        var current = CurrentUrl;
        if (!TwitchUrlHelper.TryExtractTwitchInfo(current, out _, out bool isModView, out bool isTwitch) || !isTwitch)
            return;

        var target = isModView
            ? TwitchUrlHelper.ToNormalUrl(current)
            : TwitchUrlHelper.ToModUrl(current);

        Navigate(target);
    }

    public void SetMuted(bool muted)
    {
        if (_disposed)
            return;

        Config.IsMuted = muted;
        if (Browser.CoreWebView2 != null)
            Browser.CoreWebView2.IsMuted = muted;

        UpdateMuteVisual();
        ConfigChanged?.Invoke();
    }

    public void Reload()
    {
        if (!_disposed)
            Browser.CoreWebView2?.Reload();
    }

    public void DisposeTile()
    {
        if (_disposed)
            return;

        _disposed = true;
        Browser.Dispose();
    }

    private void UpdateMuteVisual()
    {
        MuteBtn.Content = Config.IsMuted ? "MUDO" : "SOM";
        MuteBtn.Background = Config.IsMuted ? BtnIdleBg : BtnAudioOnBg;
        MuteBtn.BorderBrush = Config.IsMuted ? BorderIdleBrush : BorderFocusBrush;
    }

    private void UpdateModVisual(string url)
    {
        TwitchUrlHelper.TryExtractTwitchInfo(url, out _, out bool isModView, out bool isTwitch);

        bool active = isTwitch && isModView;
        ModBtn.Background = active ? BtnModOnBg : BtnIdleBg;
        ModBtn.BorderBrush = active ? BtnModOnBorder : BorderIdleBrush;
        ModBtn.Foreground = active ? BtnModOnFg : TextLightBrush;
        ModBtn.Opacity = isTwitch ? 1.0 : 0.4;
        ModBtn.ToolTip = active
            ? "Em Visao Moderador (clica para voltar a Visao Normal)"
            : "Em Visao Normal (clica para abrir Visao Moderador)";
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var newName = NameBox.Text.Trim();
        if (!string.IsNullOrEmpty(newName) && newName != Config.Name)
        {
            Config.Name = newName;
            ConfigChanged?.Invoke();
        }
    }

    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Keyboard.ClearFocus();
    }

    private void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Navigate(UrlBox.Text);
            Keyboard.ClearFocus();
        }
    }

    private void ModBtn_Click(object sender, RoutedEventArgs e) => ToggleModView();

    private void FocusBtn_Click(object sender, RoutedEventArgs e) => FocusRequested?.Invoke(this);

    private void ReloadBtn_Click(object sender, RoutedEventArgs e) => Reload();

    private void MuteBtn_Click(object sender, RoutedEventArgs e) => SetMuted(!Config.IsMuted);

    private async void ClearBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Browser.CoreWebView2 == null)
            return;

        var confirm = MessageBox.Show(
            $"Limpar cookies e terminar sessao em '{Config.Name}'?",
            "ChainZViewHub",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        try
        {
            ClearBtn.IsEnabled = false;
            await Browser.CoreWebView2.Profile.ClearBrowsingDataAsync();
            Browser.CoreWebView2.Reload();
        }
        finally
        {
            ClearBtn.IsEnabled = true;
        }
    }
}
