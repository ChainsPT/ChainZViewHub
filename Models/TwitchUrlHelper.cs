using System;
using System.Collections.Generic;

namespace ChainZViewHub.Models;

public static class TwitchUrlHelper
{
    private static readonly HashSet<string> ReservedPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "directory", "videos", "downloads", "jobs", "settings", "subscriptions",
        "inventory", "drops", "wallet", "u", "popout", "embed", "search",
        "login", "signup", "turbo", "prime", "moderator", "p", "store",
        "friends", "payments", "activate"
    };

    public static string NormalizeInput(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return string.Empty;

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            // Se o utilizador escreveu apenas o nome do canal (ex: "shroud"), abre na Twitch
            if (!trimmed.Contains('.') && !trimmed.Contains('/') && !trimmed.Contains(' '))
            {
                var handle = trimmed.TrimStart('@').ToLowerInvariant();
                return $"https://www.twitch.tv/{handle}";
            }

            return "https://" + trimmed;
        }

        return trimmed;
    }

    public static bool TryExtractTwitchInfo(string rawUrl, out string channel, out bool isModView, out bool isTwitch)
    {
        channel = string.Empty;
        isModView = false;
        isTwitch = false;

        var normalized = NormalizeInput(rawUrl);
        if (string.IsNullOrEmpty(normalized) || !Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
            return false;

        isTwitch = uri.Host.Equals("twitch.tv", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("www.twitch.tv", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("m.twitch.tv", StringComparison.OrdinalIgnoreCase);

        if (!isTwitch)
            return false;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return true;

        if (segments[0].Equals("moderator", StringComparison.OrdinalIgnoreCase))
        {
            isModView = true;
            if (segments.Length >= 2)
                channel = segments[1].ToLowerInvariant();
            return true;
        }

        if (!ReservedPaths.Contains(segments[0]))
            channel = segments[0].ToLowerInvariant();

        return true;
    }

    public static string ToNormalUrl(string rawUrl)
    {
        if (TryExtractTwitchInfo(rawUrl, out var channel, out var isModView, out var isTwitch) && isTwitch)
        {
            if (!string.IsNullOrEmpty(channel))
                return $"https://www.twitch.tv/{channel}";

            if (isModView)
                return "https://www.twitch.tv";
        }

        return NormalizeInput(rawUrl);
    }

    public static string ToModUrl(string rawUrl)
    {
        if (TryExtractTwitchInfo(rawUrl, out var channel, out _, out var isTwitch) && isTwitch)
        {
            return !string.IsNullOrEmpty(channel)
                ? $"https://www.twitch.tv/moderator/{channel}"
                : "https://www.twitch.tv/moderator";
        }

        return NormalizeInput(rawUrl);
    }

    public static string GetSuggestedFavoriteName(string rawUrl)
    {
        if (TryExtractTwitchInfo(rawUrl, out var channel, out _, out var isTwitch) && isTwitch)
        {
            if (!string.IsNullOrEmpty(channel))
                return channel;
        }

        var normalized = NormalizeInput(rawUrl);
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? uri.Host[4..]
                : uri.Host;
            return host;
        }

        return rawUrl.Trim();
    }
}
