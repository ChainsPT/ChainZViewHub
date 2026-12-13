using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ChainZViewHub.Models;

namespace ChainZViewHub.Controls;

public partial class ExtensionsWindow : Window
{
    private readonly IReadOnlyList<AccountTile> _tiles;
    private readonly Func<Task<(int Folders, int Errors, string? FirstError)>> _syncAllCallback;

    public ExtensionsWindow(
        IReadOnlyList<AccountTile> tiles,
        Func<Task<(int Folders, int Errors, string? FirstError)>> syncAllCallback)
    {
        InitializeComponent();
        _tiles = tiles;
        _syncAllCallback = syncAllCallback;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshListsAsync();
    }

    private async Task RefreshListsAsync()
    {
        InstalledPanel.Children.Clear();
        DiscoveredPanel.Children.Clear();

        var primaryProfile = _tiles.FirstOrDefault(t => t.Profile != null)?.Profile;
        if (primaryProfile == null)
        {
            InstalledPanel.Children.Add(MakeMutedText("Aguarda que pelo menos uma conta termine de iniciar."));
        }
        else
        {
            try
            {
                var installed = await primaryProfile.GetBrowserExtensionsAsync();
                if (installed.Count == 0)
                {
                    InstalledPanel.Children.Add(MakeMutedText("Nenhuma extensao instalada ainda. Copia uma pasta descompactada para Extensions e clica em SINCRONIZAR."));
                }
                else
                {
                    var tileBtnStyle = (Style)FindResource("TronTileButtonStyle");
                    foreach (var ext in installed)
                    {
                        var row = new DockPanel { Margin = new Thickness(2, 3, 2, 3) };

                        var actions = new StackPanel { Orientation = Orientation.Horizontal };
                        DockPanel.SetDock(actions, Dock.Right);

                        var toggleBtn = new Button
                        {
                            Content = ext.IsEnabled ? "ATIVA" : "OFF",
                            Style = tileBtnStyle,
                            Width = 52,
                            Background = ext.IsEnabled
                                ? new SolidColorBrush(Color.FromRgb(8, 66, 76))
                                : new SolidColorBrush(Color.FromRgb(14, 26, 42)),
                            BorderBrush = ext.IsEnabled
                                ? new SolidColorBrush(Color.FromRgb(0, 229, 255))
                                : new SolidColorBrush(Color.FromRgb(23, 60, 82))
                        };

                        string extId = ext.Id;
                        bool nextState = !ext.IsEnabled;
                        toggleBtn.Click += async (_, _) =>
                        {
                            foreach (var tile in _tiles)
                                await tile.SetExtensionEnabledByIdAsync(extId, nextState);

                            FeedbackText.Text = $"Extensao '{ext.Name}' {(nextState ? "ativada" : "desativada")} em todas as contas.";
                            await RefreshListsAsync();
                        };

                        var removeBtn = new Button
                        {
                            Content = "REMOVER",
                            Style = tileBtnStyle,
                            Foreground = new SolidColorBrush(Color.FromRgb(255, 154, 176))
                        };

                        removeBtn.Click += async (_, _) =>
                        {
                            foreach (var tile in _tiles)
                                await tile.RemoveExtensionByIdAsync(extId);

                            FeedbackText.Text = $"Extensao '{ext.Name}' removida dos perfis ativos (apaga tambem da pasta local para nao recarregar no arranque).";
                            await RefreshListsAsync();
                        };

                        actions.Children.Add(toggleBtn);
                        actions.Children.Add(removeBtn);
                        row.Children.Add(actions);

                        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        info.Children.Add(new TextBlock
                        {
                            Text = ext.Name,
                            FontSize = 12,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = new SolidColorBrush(Color.FromRgb(230, 247, 255))
                        });
                        info.Children.Add(new TextBlock
                        {
                            Text = $"ID: {ext.Id}",
                            FontFamily = new FontFamily("Consolas"),
                            FontSize = 10,
                            Foreground = new SolidColorBrush(Color.FromRgb(111, 148, 170))
                        });
                        row.Children.Add(info);

                        InstalledPanel.Children.Add(row);
                    }
                }
            }
            catch (Exception ex)
            {
                InstalledPanel.Children.Add(MakeMutedText($"Erro ao listar extensoes: {ex.Message}"));
            }
        }

        var discovered = ExtensionManager.DiscoverExtensions();
        if (discovered.Count == 0)
        {
            DiscoveredPanel.Children.Add(MakeMutedText($"Pasta vazia: {ConfigStore.ExtensionsFolder}"));
        }
        else
        {
            foreach (var item in discovered)
            {
                var row = new StackPanel { Margin = new Thickness(2, 2, 2, 4) };
                string mv = item.ManifestVersion > 0 ? $" [MV{item.ManifestVersion}]" : string.Empty;
                row.Children.Add(new TextBlock
                {
                    Text = $"{item.Name}{mv}",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(255, 184, 77))
                });
                row.Children.Add(new TextBlock
                {
                    Text = item.FolderPath,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(111, 148, 170)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                DiscoveredPanel.Children.Add(row);
            }
        }
    }

    private static TextBlock MakeMutedText(string text) => new()
    {
        Text = text,
        FontFamily = new FontFamily("Consolas"),
        FontSize = 11,
        Foreground = new SolidColorBrush(Color.FromRgb(111, 148, 170)),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(4)
    };

    private async void SyncBtn_Click(object sender, RoutedEventArgs e)
    {
        SyncBtn.IsEnabled = false;
        FeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255));
        FeedbackText.Text = "A sincronizar extensoes em todas as contas ativas...";

        try
        {
            var (folders, errors, firstError) = await _syncAllCallback();
            if (folders == 0)
            {
                FeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(255, 184, 77));
                FeedbackText.Text = "Nenhuma pasta com manifest.json encontrada em Extensions.";
            }
            else if (errors > 0)
            {
                FeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(255, 130, 155));
                FeedbackText.Text = $"Sincronizado com {errors} aviso(s): {firstError} (se copiaste do Edge, remove a subpasta _metadata).";
            }
            else
            {
                FeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(0, 255, 136));
                FeedbackText.Text = $"{folders} extensao(oes) sincronizada(s) com sucesso em todas as contas!";
            }

            await RefreshListsAsync();
        }
        finally
        {
            SyncBtn.IsEnabled = true;
        }
    }

    private void OpenExtFolder_Click(object sender, RoutedEventArgs e)
    {
        ExtensionManager.EnsureExtensionsFolder();
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", ConfigStore.ExtensionsFolder) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void OpenEdgeFolder_Click(object sender, RoutedEventArgs e)
    {
        var edgeDir = ExtensionManager.EdgeExtensionsFolder;
        if (!Directory.Exists(edgeDir))
        {
            FeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(255, 184, 77));
            FeedbackText.Text = "Pasta de extensoes do Microsoft Edge nao encontrada neste PC.";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", edgeDir) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}
