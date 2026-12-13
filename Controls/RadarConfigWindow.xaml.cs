using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using ChainZViewHub.Models;

namespace ChainZViewHub.Controls;

public partial class RadarConfigWindow : Window
{
    private readonly TwitchApiConfig _apiConfig;
    private readonly TwitchRadarService _radarService;

    public RadarConfigWindow(TwitchApiConfig apiConfig, TwitchRadarService radarService)
    {
        InitializeComponent();
        _apiConfig = apiConfig;
        _radarService = radarService;

        ClientIdBox.Text = apiConfig.ClientId;
        ClientSecretBox.Password = apiConfig.ClientSecret;
        IntervalBox.Text = apiConfig.PollIntervalSeconds.ToString();
        AutoSwapCheck.IsChecked = apiConfig.AutoSwitchOnOffline;
    }

    private async void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        var clientId = ClientIdBox.Text.Trim();
        var clientSecret = ClientSecretBox.Password.Trim();

        if (!int.TryParse(IntervalBox.Text.Trim(), out int interval))
            interval = 60;
        interval = Math.Clamp(interval, 30, 300);

        SaveBtn.IsEnabled = false;
        FeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255));
        FeedbackText.Text = "A testar credenciais com a Twitch (id.twitch.tv/oauth2/token)...";

        var (ok, token, expiresUtc, msg) = await _radarService.RequestAppTokenAsync(clientId, clientSecret);

        SaveBtn.IsEnabled = true;

        if (!ok)
        {
            FeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(255, 110, 130));
            FeedbackText.Text = msg;
            return;
        }

        _apiConfig.ClientId = clientId;
        _apiConfig.ClientSecret = clientSecret;
        _apiConfig.CachedToken = token;
        _apiConfig.TokenExpiresUtc = expiresUtc;
        _apiConfig.PollIntervalSeconds = interval;
        _apiConfig.AutoSwitchOnOffline = AutoSwapCheck.IsChecked == true;

        DialogResult = true;
        Close();
    }

    private void ClearBtn_Click(object sender, RoutedEventArgs e)
    {
        _apiConfig.ClientId = string.Empty;
        _apiConfig.ClientSecret = string.Empty;
        _apiConfig.CachedToken = string.Empty;
        _apiConfig.TokenExpiresUtc = DateTime.MinValue;
        _apiConfig.AutoSwitchOnOffline = false;

        DialogResult = true;
        Close();
    }

    private void OpenDevConsole_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://dev.twitch.tv/login") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
