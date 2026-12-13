using System.Text.Json;

namespace ChainZViewHub.Models;

public sealed record AutopilotSettings(
    bool Eco,
    bool Watchdog,
    bool AutoChest,
    bool CleanSecondaryUi,
    bool IsPrimary);

public static class AutopilotScript
{
    private static readonly JsonSerializerOptions CamelJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const string CoreScript = """
        (function () {
            if (window.__czHubInstalled) return;
            window.__czHubInstalled = true;

            var CLEAN_STYLE_ID = 'cz-clean-ui-style';
            var lastChestClick = 0;
            var lastErrorReport = 0;
            var lastVideoTime = -1;
            var stalledTicks = 0;

            function isTwitchHost() {
                try {
                    return location.hostname && location.hostname.indexOf('twitch.tv') !== -1;
                } catch (e) {
                    return false;
                }
            }

            function applyEcoPrefs(cfg) {
                if (!cfg || !cfg.eco || !isTwitchHost()) return;
                try {
                    localStorage.setItem('video-quality', '{"default":"160p30"}');
                    localStorage.setItem('mature', 'true');
                } catch (e) { }
            }

            function applyCleanUi(cfg) {
                if (!isTwitchHost()) return;

                var existing = document.getElementById(CLEAN_STYLE_ID);
                var path = (location.pathname || '').toLowerCase();
                var skipPage = path.indexOf('/drops') === 0 ||
                               path.indexOf('/moderator') === 0 ||
                               path.indexOf('/settings') === 0;

                if (!cfg || !cfg.cleanSecondaryUi || cfg.isPrimary || skipPage) {
                    if (existing) existing.remove();
                    return;
                }

                var css = '.side-nav { display: none !important; }\n';
                if (cfg.autoChest) {
                    // Esconde o chat pesado mas mantem a barra de pontos montada para o Auto-Bau
                    css += '.channel-leaderboard, .chat-list--default, .chat-scrollable-area__message-container, .stream-chat-header, [data-a-target="chat-input"] { display: none !important; }\n';
                    css += '.right-column { width: 110px !important; min-width: 110px !important; }\n';
                } else {
                    css += '.right-column { display: none !important; }\n';
                }

                if (!existing) {
                    var parent = document.head || document.documentElement;
                    if (!parent) return;
                    existing = document.createElement('style');
                    existing.id = CLEAN_STYLE_ID;
                    parent.appendChild(existing);
                }

                if (existing.textContent !== css) {
                    existing.textContent = css;
                }
            }

            function postHost(msg) {
                try {
                    if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {
                        window.chrome.webview.postMessage(msg);
                    }
                } catch (e) { }
            }

            function tryClaimChest(cfg) {
                if (!cfg || !cfg.autoChest || !isTwitchHost()) return;

                var now = Date.now();
                if (now - lastChestClick < 5000) return;

                var btn = null;
                var icon = document.querySelector('.claimable-bonus__icon');
                if (icon) {
                    btn = icon.closest('button') || icon;
                }

                if (!btn) {
                    var summary = document.querySelector('.community-points-summary');
                    if (summary) {
                        btn = summary.querySelector(
                            'button[aria-label="Claim Bonus"], ' +
                            'button[aria-label*="Bonus" i], ' +
                            'button[aria-label*="Bónus" i], ' +
                            'button[aria-label*="Bônus" i], ' +
                            'button[aria-label*="Resgatar" i]'
                        );
                    }
                }

                if (btn && !btn.disabled) {
                    lastChestClick = now;
                    btn.click();
                    postHost('chest:claimed');
                }
            }

            function checkWatchdog(cfg) {
                if (!cfg || !cfg.watchdog || !isTwitchHost()) return;

                var path = (location.pathname || '').toLowerCase();
                if (path === '/' ||
                    path.indexOf('/drops') === 0 ||
                    path.indexOf('/directory') === 0 ||
                    path.indexOf('/settings') === 0 ||
                    path.indexOf('/login') === 0) {
                    stalledTicks = 0;
                    return;
                }

                var now = Date.now();
                if (now - lastErrorReport < 25000) return;

                var playerRoot = document.querySelector('.video-player, [data-a-target="video-player"]');
                if (!playerRoot) return;

                var text = playerRoot.innerText || '';
                var match = text.match(/#\s*(1000|2000|3000|4000|5000)\b/);
                if (match) {
                    lastErrorReport = now;
                    stalledTicks = 0;
                    postHost('watchdog:error:' + match[1]);
                    return;
                }

                var video = playerRoot.querySelector('video');
                if (video && !video.paused && !video.ended && video.readyState >= 2) {
                    if (lastVideoTime >= 0 && Math.abs(video.currentTime - lastVideoTime) < 0.01) {
                        stalledTicks++;
                        if (stalledTicks >= 10) {
                            lastErrorReport = now;
                            stalledTicks = 0;
                            postHost('watchdog:freeze');
                        }
                    } else {
                        lastVideoTime = video.currentTime;
                        stalledTicks = 0;
                    }
                } else {
                    stalledTicks = 0;
                    lastVideoTime = -1;
                }
            }

            window.__czHubApplyConfig = function (newCfg) {
                window.__czHubConfig = newCfg;
                applyEcoPrefs(newCfg);
                applyCleanUi(newCfg);
            };

            applyEcoPrefs(window.__czHubConfig);

            if (document.readyState === 'loading') {
                document.addEventListener('DOMContentLoaded', function () {
                    applyCleanUi(window.__czHubConfig);
                });
            } else {
                applyCleanUi(window.__czHubConfig);
            }

            setInterval(function () {
                var cfg = window.__czHubConfig;
                applyCleanUi(cfg);
                tryClaimChest(cfg);
                checkWatchdog(cfg);
            }, 4000);
        })();
        """;

    public static string BuildDocumentScript(AutopilotSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, CamelJson);
        return $"window.__czHubConfig = {json};\n{CoreScript}";
    }

    public static string BuildApplyConfigCall(AutopilotSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, CamelJson);
        return $"if (window.__czHubApplyConfig) {{ window.__czHubApplyConfig({json}); }}";
    }
}
