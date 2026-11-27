using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Playout;

public partial class TitleColorWindow : Window
{
    static readonly string[] Palette =
    [
        "#101828", "#1C2030", "#000000", "#FFFFFF", "#F4F7FB", "#D0D6E4",
        "#E53935", "#C62828", "#F0A020", "#F5D76E", "#1B8F3A", "#7DCEA0",
        "#1565C0", "#90CAF9", "#6A1B9A", "#CE93D8"
    ];

    public string Hex { get; private set; } = "#FFFFFF";

    public TitleColorWindow(string current)
    {
        InitializeComponent();
        HexBox.Text = current;
        foreach (var hex in Palette)
        {
            var button = new Button
            {
                Width = 28,
                Height = 22,
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(Read(hex)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x42, 0x58)),
                Tag = hex
            };
            button.Click += (_, _) => HexBox.Text = hex;
            Swatches.Children.Add(button);
        }
    }

    void Use_Click(object sender, RoutedEventArgs e)
    {
        if (!TryRead(HexBox.Text, out var color))
        {
            HexBox.BorderBrush = Brushes.IndianRed;
            return;
        }
        Hex = ToHex(color);
        DialogResult = true;
    }

    public static bool TryRead(string text, out Color color)
    {
        color = default;
        var hex = text.Trim();
        if (hex.StartsWith('#'))
            hex = hex[1..];
        if (hex.Length != 6)
            return false;
        try
        {
            var value = Convert.ToInt32(hex, 16);
            color = Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string ToHex(Color color) =>
        "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");

    static Color Read(string hex)
    {
        TryRead(hex, out var color);
        return color;
    }
}
