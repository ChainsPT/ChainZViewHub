using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ChainZViewHub.Models;

public sealed record DiscoveredExtension(string Name, string FolderPath, int ManifestVersion);

public static class ExtensionManager
{
    public static string EdgeExtensionsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Edge", "User Data", "Default", "Extensions");

    public static void EnsureExtensionsFolder()
    {
        Directory.CreateDirectory(ConfigStore.ExtensionsFolder);
        var readmePath = Path.Combine(ConfigStore.ExtensionsFolder, "LEIA-ME.txt");

        if (!File.Exists(readmePath))
        {
            const string content = """
                CHAINZVIEWHUB - PASTA DE EXTENSOES (7TV / BetterTTV / FrankerFaceZ)
                ===================================================================

                Como adicionar uma extensao (ex.: 7TV ou BetterTTV):
                1. Instala a extensao no Microsoft Edge (ou descarrega a versao descompactada em Manifest V3).
                2. Abre a pasta de extensoes do Edge:
                   %LocalAppData%\Microsoft\Edge\User Data\Default\Extensions
                3. Copia a pasta da extensao (ou a subpasta da versao que contem o ficheiro manifest.json)
                   para dentro desta pasta (ex.: Extensions\7TV\manifest.json).
                4. Se a pasta copiada do Edge tiver uma subpasta chamada "_metadata", apaga essa subpasta
                   caso o WebView2 devolva erro de acesso ao carregar.
                5. No ChainZViewHub, clica em EXT -> SINCRONIZAR AGORA.

                Nota: evita adblockers se estiveres a fazer Drops da Twitch, pois podem interferir com a contagem.
                """;
            try
            {
                File.WriteAllText(readmePath, content);
            }
            catch
            {
            }
        }
    }

    public static List<DiscoveredExtension> DiscoverExtensions()
    {
        EnsureExtensionsFolder();
        var list = new List<DiscoveredExtension>();

        try
        {
            var manifests = Directory.GetFiles(ConfigStore.ExtensionsFolder, "manifest.json", SearchOption.AllDirectories);
            foreach (var manifestPath in manifests)
            {
                var dir = Path.GetDirectoryName(manifestPath);
                if (string.IsNullOrWhiteSpace(dir))
                    continue;

                var dirName = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(dirName) || dirName.StartsWith('_') || dirName.StartsWith('.'))
                    continue;

                string name = dirName;
                int manifestVersion = 0;

                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                    if (doc.RootElement.TryGetProperty("name", out var nameProp))
                    {
                        var rawName = nameProp.GetString();
                        if (!string.IsNullOrWhiteSpace(rawName) && !rawName.StartsWith("__MSG_", StringComparison.Ordinal))
                            name = rawName;
                    }

                    if (doc.RootElement.TryGetProperty("manifest_version", out var mvProp) &&
                        mvProp.TryGetInt32(out int mv))
                    {
                        manifestVersion = mv;
                    }
                }
                catch
                {
                }

                list.Add(new DiscoveredExtension(name, dir, manifestVersion));
            }
        }
        catch
        {
        }

        return list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
