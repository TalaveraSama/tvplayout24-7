using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Playout;

public partial class OptionsWindow : Window
{
    public string ApiKey => KeyBox.Password.Trim();
    public double Volume => VolumeSlider.Value;
    public int Monitor => Math.Max(0, MonitorBox.SelectedIndex);
    public bool ShowGraphic => GraphicBox.IsChecked == true;
    public bool Mode247 => Mode247Box.IsChecked == true;
    public int EverySeconds { get; private set; } = 180;
    public int HoldSeconds { get; private set; } = 12;
    public string LogoPath { get; private set; }

    public OptionsWindow(AppSession session)
    {
        InitializeComponent();
        KeyBox.Password = session.TmdbApiKey ?? "";
        VolumeSlider.Value = Math.Clamp(session.Volume, 0, 1);
        GraphicBox.IsChecked = session.TitleAuto;
        Mode247Box.IsChecked = session.Mode247;
        EveryBox.Text = Math.Max(1, session.TitleEverySeconds / 60).ToString();
        HoldBox.Text = Math.Clamp(session.TitleHoldSeconds, 5, 30).ToString();
        LogoPath = session.LogoPath ?? "";
        ShowLogoName();
        FillMonitors(session.Monitor);
    }

    private void FillMonitors(int selected)
    {
        var screens = Monitors.All();
        MonitorBox.Items.Clear();
        for (var i = 0; i < screens.Count; i++)
            MonitorBox.Items.Add(i == 0 ? $"Pantalla {i + 1} (principal)" : $"Pantalla {i + 1}");
        if (MonitorBox.Items.Count == 0)
            MonitorBox.Items.Add("Esta pantalla");
        if (selected < 0 || selected >= MonitorBox.Items.Count)
            selected = MonitorBox.Items.Count - 1;
        MonitorBox.SelectedIndex = selected;
    }

    private void BrowseLogo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Imagen|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) != true)
            return;
        LogoPath = dialog.FileName;
        ShowLogoName();
    }

    private void ClearLogo_Click(object sender, RoutedEventArgs e)
    {
        LogoPath = "";
        ShowLogoName();
    }

    private void ShowLogoName()
    {
        LogoText.Text = string.IsNullOrWhiteSpace(LogoPath) || !File.Exists(LogoPath)
            ? "Sin logo"
            : Path.GetFileName(LogoPath);
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(EveryBox.Text, out var minutes))
            minutes = 3;
        if (!int.TryParse(HoldBox.Text, out var seconds))
            seconds = 12;
        EverySeconds = Math.Clamp(minutes, 1, 60) * 60;
        HoldSeconds = Math.Clamp(seconds, 5, 30);
        DialogResult = true;
    }
}
