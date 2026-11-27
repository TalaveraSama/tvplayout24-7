using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Playout;

/// <summary>Editor sencillo para decidir qué texto de la plantilla recibe cada dato del programa.</summary>
public sealed class TitleFieldsWindow : Window
{
    private static readonly SolidColorBrush Inks = new(Color.FromRgb(0xE7, 0xED, 0xF7));
    private static readonly SolidColorBrush Muted = new(Color.FromRgb(0x9A, 0xA6, 0xB8));
    private static readonly SolidColorBrush Surface = new(Color.FromRgb(0x1C, 0x23, 0x30));

    private readonly Dictionary<string, ComboBox> _modes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextBox> _texts = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string>? Result { get; private set; }

    public TitleFieldsWindow(string templateName, IReadOnlyList<TitleTemplates.TemplateField> fields,
        IReadOnlyDictionary<string, string>? current)
    {
        Title = "Campos de la plantilla · " + templateName;
        Width = 560;
        Height = Math.Min(620, 190 + fields.Count * 74);
        Background = new SolidColorBrush(Color.FromRgb(0x11, 0x16, 0x1E));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;

        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var save = new Button { Content = "Guardar", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancelar", Padding = new Thickness(16, 6, 16, 6) };
        save.Click += (_, _) => Commit();
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        var list = new StackPanel();
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);

        var header = new TextBlock
        {
            Text = "Elige qué dato del programa entra en cada texto de la plantilla.",
            Foreground = Muted,
            Margin = new Thickness(0, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap
        };
        list.Children.Add(header);

        foreach (var field in fields)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            row.Children.Add(new TextBlock
            {
                Text = $"{field.Name}   (ejemplo: \"{field.Sample}\")",
                Foreground = Inks,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var combo = new ComboBox { Width = 210, Background = Surface, Foreground = Inks };
            combo.Items.Add("Título del programa");
            combo.Items.Add("Subtítulo / género");
            combo.Items.Add("Texto fijo");
            combo.Items.Add("Dejar el del archivo");
            var text = new TextBox { Width = 250, Background = Surface, Foreground = Inks, Margin = new Thickness(6, 0, 0, 0) };
            var mode = "keep";
            var fixedText = "";
            if (current is not null && current.TryGetValue(field.Name, out var rule))
            {
                if (rule.StartsWith("fixed:", StringComparison.OrdinalIgnoreCase))
                {
                    mode = "fixed";
                    fixedText = rule["fixed:".Length..];
                }
                else
                {
                    mode = rule.ToLowerInvariant();
                }
            }
            combo.SelectedIndex = mode switch { "title" => 0, "line" => 1, "fixed" => 2, _ => 3 };
            text.Text = fixedText;
            text.IsEnabled = mode == "fixed";
            combo.SelectionChanged += (_, _) => text.IsEnabled = combo.SelectedIndex == 2;
            line.Children.Add(combo);
            line.Children.Add(text);
            row.Children.Add(line);
            list.Children.Add(row);
            _modes[field.Name] = combo;
            _texts[field.Name] = text;
        }
    }

    private void Commit()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _modes)
        {
            var rule = pair.Value.SelectedIndex switch
            {
                0 => "title",
                1 => "line",
                2 => "fixed:" + _texts[pair.Key].Text,
                _ => "keep"
            };
            map[pair.Key] = rule;
        }
        Result = map;
        if (IsLoaded)
            DialogResult = true;
        else
            Close();
    }
}
