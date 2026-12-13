using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ChainZViewHub.Models;

public class AccountConfig
{
    public string ProfileId { get; set; } = "conta_01";
    public string Name { get; set; } = "Conta 1";
    public string LastUrl { get; set; } = "https://www.twitch.tv";
    public bool IsMuted { get; set; } = true;
}

public class FavoriteChannel
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool HasMod { get; set; }
}

public class PresetProfile
{
    public string Name { get; set; } = "Preset";
    public int ActiveAccounts { get; set; } = 2;
    public string ColumnsMode { get; set; } = "Auto";
    public string ViewMode { get; set; } = "ModFirst";
    public bool EcoMode { get; set; } = true;
    public bool WatchdogEnabled { get; set; } = true;
    public bool AutoChestEnabled { get; set; } = true;
    public bool CleanSecondaryUi { get; set; } = true;
    public List<string> AccountUrls { get; set; } = new();
    public List<bool> AccountMuted { get; set; } = new();
}

public class TwitchApiConfig
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string CachedToken { get; set; } = string.Empty;
    public DateTime TokenExpiresUtc { get; set; } = DateTime.MinValue;
    public bool AutoSwitchOnOffline { get; set; }
    public int PollIntervalSeconds { get; set; } = 60;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);
}

public class HubConfig
{
    public int ActiveAccounts { get; set; } = 2;
    public string DefaultUrl { get; set; } = "https://www.twitch.tv";
    public string ColumnsMode { get; set; } = "Auto";
    public string ViewMode { get; set; } = "ModFirst";
    public bool EcoMode { get; set; } = true;
    public bool WatchdogEnabled { get; set; } = true;
    public bool AutoChestEnabled { get; set; } = true;
    public bool CleanSecondaryUi { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; }
    public TwitchApiConfig TwitchApi { get; set; } = new();
    public List<AccountConfig> Accounts { get; set; } = new();
    public List<FavoriteChannel> Favorites { get; set; } = new();
    public List<PresetProfile> Presets { get; set; } = new();
}

public static class ConfigStore
{
    public const int MinAccounts = 2;
    public const int MaxAccounts = 10;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string BaseFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ChainZViewHub");

    public static string UserDataFolder => Path.Combine(BaseFolder, "UserData");
    public static string ExtensionsFolder => Path.Combine(BaseFolder, "Extensions");
    public static string ConfigFilePath => Path.Combine(BaseFolder, "config.json");

    public static HubConfig Load()
    {
        Directory.CreateDirectory(BaseFolder);
        Directory.CreateDirectory(ExtensionsFolder);
        HubConfig config = new();

        if (File.Exists(ConfigFilePath))
        {
            try
            {
                var json = File.ReadAllText(ConfigFilePath);
                var loaded = JsonSerializer.Deserialize<HubConfig>(json);
                if (loaded != null)
                    config = loaded;
            }
            catch
            {
                config = new HubConfig();
            }
        }

        config.ActiveAccounts = Math.Clamp(config.ActiveAccounts, MinAccounts, MaxAccounts);
        config.Accounts ??= new List<AccountConfig>();
        config.Favorites ??= new List<FavoriteChannel>();
        config.Presets ??= new List<PresetProfile>();
        config.TwitchApi ??= new TwitchApiConfig();
        config.TwitchApi.PollIntervalSeconds = Math.Clamp(config.TwitchApi.PollIntervalSeconds, 30, 300);

        if (config.ViewMode is not ("Normal" or "ModFirst" or "ModAll"))
            config.ViewMode = "ModFirst";

        for (int i = config.Accounts.Count; i < MaxAccounts; i++)
        {
            int num = i + 1;
            config.Accounts.Add(new AccountConfig
            {
                ProfileId = $"conta_{num:D2}",
                Name = $"Conta {num}",
                LastUrl = config.DefaultUrl,
                IsMuted = num > 1
            });
        }

        if (config.Presets.Count == 0)
        {
            config.Presets.Add(new PresetProfile
            {
                Name = "Moderacao (4)",
                ActiveAccounts = 4,
                ColumnsMode = "2",
                ViewMode = "ModFirst",
                EcoMode = true,
                WatchdogEnabled = true,
                AutoChestEnabled = true,
                CleanSecondaryUi = true,
                AccountMuted = new List<bool> { false, true, true, true }
            });

            config.Presets.Add(new PresetProfile
            {
                Name = "Farm Eco (10)",
                ActiveAccounts = 10,
                ColumnsMode = "5",
                ViewMode = "Normal",
                EcoMode = true,
                WatchdogEnabled = true,
                AutoChestEnabled = true,
                CleanSecondaryUi = true,
                AccountMuted = new List<bool> { true, true, true, true, true, true, true, true, true, true }
            });

            config.Presets.Add(new PresetProfile
            {
                Name = "Multi-2",
                ActiveAccounts = 2,
                ColumnsMode = "2",
                ViewMode = "Normal",
                EcoMode = false,
                WatchdogEnabled = true,
                AutoChestEnabled = true,
                CleanSecondaryUi = false,
                AccountMuted = new List<bool> { false, true }
            });
        }

        Save(config);
        return config;
    }

    public static void Save(HubConfig config)
    {
        try
        {
            Directory.CreateDirectory(BaseFolder);
            var json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch
        {
        }
    }
}
