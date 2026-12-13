using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ChainZViewHub.Models;

public sealed class LiveStreamInfo
{
    public string UserLogin { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public string GameName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public int ViewerCount { get; init; }
    public DateTime StartedAtUtc { get; init; }

    public string CompactViewers => ViewerCount >= 1000
        ? $"{ViewerCount / 1000.0:0.0}K"
        : ViewerCount.ToString(CultureInfo.InvariantCulture);

    public string UptimeText
    {
        get
        {
            if (StartedAtUtc == DateTime.MinValue)
                return string.Empty;

            var span = DateTime.UtcNow - StartedAtUtc;
            if (span.TotalMinutes < 1)
                return "<1m";

            return span.TotalHours >= 1
                ? $"{(int)span.TotalHours}h {span.Minutes:D2}m"
                : $"{span.Minutes}m";
        }
    }
}

public sealed class TwitchRadarService
{
    private const string TokenEndpoint = "https://id.twitch.tv/oauth2/token";
    private const string StreamsEndpoint = "https://api.twitch.tv/helix/streams";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = string.Empty;

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }

    private sealed class HelixStreamsResponse
    {
        [JsonPropertyName("data")]
        public List<HelixStreamItem>? Data { get; set; }
    }

    private sealed class HelixStreamItem
    {
        [JsonPropertyName("user_login")]
        public string UserLogin { get; set; } = string.Empty;

        [JsonPropertyName("user_name")]
        public string UserName { get; set; } = string.Empty;

        [JsonPropertyName("game_name")]
        public string GameName { get; set; } = string.Empty;

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("viewer_count")]
        public int ViewerCount { get; set; }

        [JsonPropertyName("started_at")]
        public DateTime StartedAt { get; set; }
    }

    public async Task<(bool Ok, string Token, DateTime ExpiresUtc, string Message)> RequestAppTokenAsync(
        string clientId,
        string clientSecret)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            return (false, string.Empty, DateTime.MinValue, "Preenche o Client ID e o Client Secret.");

        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId.Trim(),
                ["client_secret"] = clientSecret.Trim(),
                ["grant_type"] = "client_credentials"
            });

            using var response = await Http.PostAsync(TokenEndpoint, content);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                return (false, string.Empty, DateTime.MinValue,
                    $"Twitch recusou as credenciais (HTTP {status}). Verifica Client ID e Secret.");
            }

            var payload = await response.Content.ReadFromJsonAsync<TokenResponse>();
            if (payload == null || string.IsNullOrWhiteSpace(payload.AccessToken))
                return (false, string.Empty, DateTime.MinValue, "Resposta OAuth invalida da Twitch.");

            var expires = DateTime.UtcNow.AddSeconds(Math.Max(60, payload.ExpiresIn - 120));
            return (true, payload.AccessToken, expires, "Ligacao Helix confirmada com sucesso!");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, DateTime.MinValue, $"Erro de rede: {ex.Message}");
        }
    }

    public async Task<(bool Ok, Dictionary<string, LiveStreamInfo> Streams, string? Error)> FetchLiveStreamsAsync(
        TwitchApiConfig apiConfig,
        IEnumerable<string> rawLogins)
    {
        var result = new Dictionary<string, LiveStreamInfo>(StringComparer.OrdinalIgnoreCase);

        if (!apiConfig.IsConfigured)
            return (false, result, "Radar nao configurado");

        var logins = rawLogins
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (logins.Count == 0)
            return (true, result, null);

        if (!await EnsureValidTokenAsync(apiConfig))
            return (false, result, "Falha ao obter App Access Token");

        try
        {
            for (int offset = 0; offset < logins.Count; offset += 100)
            {
                var batch = logins.Skip(offset).Take(100).ToList();
                var query = string.Join("&", batch.Select(l => $"user_login={Uri.EscapeDataString(l)}"));
                var url = $"{StreamsEndpoint}?{query}";

                var response = await SendHelixGetAsync(url, apiConfig);

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    response.Dispose();
                    apiConfig.CachedToken = string.Empty;
                    apiConfig.TokenExpiresUtc = DateTime.MinValue;

                    if (!await EnsureValidTokenAsync(apiConfig))
                        return (false, result, "Token expirado ou invalido");

                    response = await SendHelixGetAsync(url, apiConfig);
                }

                using (response)
                {
                    if (!response.IsSuccessStatusCode)
                        return (false, result, $"Helix HTTP {(int)response.StatusCode}");

                    var payload = await response.Content.ReadFromJsonAsync<HelixStreamsResponse>();
                    if (payload?.Data == null)
                        continue;

                    foreach (var item in payload.Data)
                    {
                        if (string.IsNullOrWhiteSpace(item.UserLogin))
                            continue;

                        result[item.UserLogin] = new LiveStreamInfo
                        {
                            UserLogin = item.UserLogin.ToLowerInvariant(),
                            UserName = string.IsNullOrWhiteSpace(item.UserName) ? item.UserLogin : item.UserName,
                            GameName = item.GameName ?? string.Empty,
                            Title = item.Title ?? string.Empty,
                            ViewerCount = item.ViewerCount,
                            StartedAtUtc = item.StartedAt.ToUniversalTime()
                        };
                    }
                }
            }

            return (true, result, null);
        }
        catch (Exception ex)
        {
            return (false, result, ex.Message);
        }
    }

    private async Task<bool> EnsureValidTokenAsync(TwitchApiConfig apiConfig)
    {
        if (!string.IsNullOrWhiteSpace(apiConfig.CachedToken) &&
            apiConfig.TokenExpiresUtc > DateTime.UtcNow.AddMinutes(5))
        {
            return true;
        }

        var (ok, token, expiresUtc, _) = await RequestAppTokenAsync(apiConfig.ClientId, apiConfig.ClientSecret);
        if (!ok)
            return false;

        apiConfig.CachedToken = token;
        apiConfig.TokenExpiresUtc = expiresUtc;
        return true;
    }

    private static Task<HttpResponseMessage> SendHelixGetAsync(string url, TwitchApiConfig apiConfig)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiConfig.CachedToken);
        req.Headers.Add("Client-Id", apiConfig.ClientId.Trim());
        return Http.SendAsync(req);
    }
}
