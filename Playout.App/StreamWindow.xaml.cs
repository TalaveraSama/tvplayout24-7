using System.Windows;
using System.Windows.Controls;

namespace Playout;

public partial class StreamWindow : Window
{
    readonly List<StreamDestination> _items;
    bool _filling;

    public int VideoKbps { get; private set; } = 4500;
    public int AudioDelayFrames { get; private set; } = 0;

    public StreamWindow(IEnumerable<StreamDestination> destinations, int videoKbps, int audioDelayFrames)
    {
        InitializeComponent();
        _items = destinations.Select(Copy).ToList();
        DestinationList.ItemsSource = _items;
        foreach (var platform in StreamAddress.Platforms)
            PlatformBox.Items.Add(platform);
        VideoKbps = videoKbps < 800 ? 4500 : videoKbps;
        AudioDelayFrames = Math.Clamp(audioDelayFrames, 0, 10);
        AudioDelaySlider.Value = AudioDelayFrames * 40;
        AudioDelayText.Text = $"{AudioDelayFrames * 40} ms";
        FillBitrates(VideoKbps);
        if (_items.Count > 0)
            DestinationList.SelectedIndex = 0;
    }

    public IReadOnlyList<StreamDestination> Destinations => _items;

    void FillBitrates(int kbps)
    {
        BitrateBox.Items.Clear();
        if (!StreamProfiles.All.Any(profile => profile.Kbps == kbps))
            BitrateBox.Items.Add(new ComboBoxItem { Content = $"{kbps / 1000d:0.#} Mb/s (actual)", Tag = kbps.ToString() });
        foreach (var profile in StreamProfiles.All)
            BitrateBox.Items.Add(new ComboBoxItem { Content = profile.Label, Tag = profile.Kbps.ToString() });
        SelectBitrate(kbps);
    }

    void SelectBitrate(int kbps)
    {
        var target = kbps.ToString();
        for (var i = 0; i < BitrateBox.Items.Count; i++)
        {
            if (BitrateBox.Items[i] is ComboBoxItem item && (string?)item.Tag == target)
            {
                BitrateBox.SelectedIndex = i;
                return;
            }
        }
        var nearest = StreamProfiles.Nearest(kbps).Kbps.ToString();
        for (var i = 0; i < BitrateBox.Items.Count; i++)
        {
            if (BitrateBox.Items[i] is ComboBoxItem item && (string?)item.Tag == nearest)
            {
                BitrateBox.SelectedIndex = i;
                return;
            }
        }
    }

    void Add_Click(object sender, RoutedEventArgs e)
    {
        var item = new StreamDestination
        {
            Name = "YouTube",
            Platform = "YouTube",
            Server = StreamAddress.DefaultServer("YouTube")
        };
        _items.Add(item);
        DestinationList.Items.Refresh();
        DestinationList.SelectedItem = item;
    }

    void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (DestinationList.SelectedItem is not StreamDestination item)
            return;
        _items.Remove(item);
        DestinationList.Items.Refresh();
        ClearForm();
    }

    void Destination_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (DestinationList.SelectedItem is not StreamDestination item)
        {
            ClearForm();
            return;
        }
        _filling = true;
        NameBox.Text = item.Name;
        PlatformBox.SelectedItem = item.Platform;
        ServerBox.Text = item.Server;
        KeyBox.Password = item.Key;
        EnabledBox.IsChecked = item.Enabled;
        _filling = false;
    }

    void Platform_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || PlatformBox.SelectedItem is not string platform)
            return;
        if (string.IsNullOrWhiteSpace(ServerBox.Text) || StreamAddress.Platforms.Any(name => ServerBox.Text == StreamAddress.DefaultServer(name)))
            ServerBox.Text = StreamAddress.DefaultServer(platform);
        if (string.IsNullOrWhiteSpace(NameBox.Text) || StreamAddress.Platforms.Contains(NameBox.Text))
            NameBox.Text = platform;
        SelectBitrate(StreamProfiles.Recommended(platform).Kbps);
    }

    void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (DestinationList.SelectedItem is not StreamDestination item)
            return;
        var platform = PlatformBox.SelectedItem as string ?? "Otra";
        item.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? platform : NameBox.Text.Trim();
        item.Platform = platform;
        item.Server = ServerBox.Text.Trim();
        item.Key = KeyBox.Password.Trim();
        item.Enabled = EnabledBox.IsChecked == true;
        DestinationList.Items.Refresh();
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        Apply_Click(this, e);
        if (BitrateBox.SelectedItem is ComboBoxItem item && int.TryParse((string?)item.Tag, out var kbps))
            VideoKbps = kbps;
        AudioDelayFrames = (int)Math.Round(AudioDelaySlider.Value / 40d);
        DialogResult = true;
    }

    void AudioDelay_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        AudioDelayFrames = (int)Math.Round(e.NewValue / 40d);
        AudioDelayText.Text = $"{AudioDelayFrames * 40} ms";
    }

    void ClearForm()
    {
        _filling = true;
        NameBox.Text = "";
        ServerBox.Text = "";
        KeyBox.Password = "";
        EnabledBox.IsChecked = false;
        _filling = false;
    }

    static StreamDestination Copy(StreamDestination source) => new()
    {
        Name = source.Name,
        Platform = source.Platform,
        Server = source.Server,
        Key = source.Key,
        Enabled = source.Enabled
    };
}
