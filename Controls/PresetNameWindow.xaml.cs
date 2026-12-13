using System.Windows;
using System.Windows.Input;

namespace ChainZViewHub.Controls;

public partial class PresetNameWindow : Window
{
    public string PresetName => NameBox.Text.Trim();
    public bool IncludeUrls => IncludeUrlsCheck.IsChecked == true;

    public PresetNameWindow(string suggestedName)
    {
        InitializeComponent();
        NameBox.Text = suggestedName;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PresetName))
            return;

        DialogResult = true;
        Close();
    }

    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            SaveBtn_Click(sender, e);
        else if (e.Key == Key.Escape)
            CancelBtn_Click(sender, e);
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
