using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Playout.Core;

namespace Playout;

/// <summary>
/// Configuración de series: una serie = un horario fijo, pases por día y episodios por pase.
/// La serie continúa episodio a episodio cada día hasta agotarse (el cursor se guarda en la sesión).
/// </summary>
public sealed class SeriesWindow : Window
{
    private static readonly SolidColorBrush Ink = new(Color.FromRgb(0xE7, 0xED, 0xF7));
    private static readonly SolidColorBrush Muted = new(Color.FromRgb(0x9A, 0xA6, 0xB8));
    private static readonly SolidColorBrush Accent = new(Color.FromRgb(0x4F, 0x8E, 0xF7));
    private static readonly SolidColorBrush Field = new(Color.FromRgb(0x1C, 0x20, 0x30));

    private readonly List<SeriesSlot> _slots = [];
    private readonly ListBox _list;
    private readonly TextBox _name = MakeField();
    private readonly TextBox _hour = MakeField();
    private readonly TextBox _passes = MakeField();
    private readonly TextBox _episodes = MakeField();
    private readonly TextBox _root = MakeField();
    private readonly TextBox _repeatPasses = MakeField();

    public List<SeriesSlot>? Result { get; private set; }

    public SeriesWindow(IReadOnlyList<SeriesSlot> current)
    {
        Title = "Configuración de series";
        Width = 620;
        Height = 500;
        MinHeight = 420;
        Background = new SolidColorBrush(Color.FromRgb(0x11, 0x16, 0x1E));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _slots = current.Select(slot => slot).ToList();

        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var accept = new Button { Content = "Aceptar", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancelar", Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        accept.Click += (_, _) => Commit();
        buttons.Children.Add(accept);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(body);

        var left = new StackPanel();
        Grid.SetColumn(left, 0);
        left.Children.Add(new TextBlock { Text = "Series programadas", Foreground = Accent, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        _list = new ListBox
        {
            Background = Field,
            Foreground = Ink,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x33, 0x48)),
            Height = 320
        };
        _list.SelectionChanged += (_, _) => LoadSelected();
        left.Children.Add(_list);
        var addRemove = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var add = new Button { Content = "Agregar serie…", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0) };
        var remove = new Button { Content = "Quitar", Padding = new Thickness(10, 5, 10, 5) };
        add.Click += (_, _) => AddSeries();
        remove.Click += (_, _) => RemoveSelected();
        addRemove.Children.Add(add);
        addRemove.Children.Add(remove);
        left.Children.Add(addRemove);

        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        right.Children.Add(new TextBlock { Text = "Detalle de la serie", Foreground = Accent, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        right.Children.Add(Label("Nombre de la serie"));
        right.Children.Add(_name);
        right.Children.Add(Label("Carpeta de episodios"));
        right.Children.Add(_root);
        right.Children.Add(Label("Hora del primer pase (HH:mm)"));
        right.Children.Add(_hour);
        right.Children.Add(Label("Pases por día (sencillo=1, doble=2)"));
        right.Children.Add(_passes);
        right.Children.Add(Label("Episodios nuevos por día"));
        right.Children.Add(_episodes);
        right.Children.Add(Label("Pases que repiten el primer episodio del día"));
        right.Children.Add(_repeatPasses);
        var save = new Button { Content = "Guardar cambios", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        save.Click += (_, _) => SaveSelected();
        right.Children.Add(save);
        right.Children.Add(new TextBlock
        {
            Text = "Pase sencillo: un episodio nuevo diario. Pase doble: dos episodios consecutivos. Los pases adicionales pueden reemitir el primer episodio del día. Al agotarse, la serie no vuelve al episodio 1; la parrilla rellena con películas y musicales.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 11
        });

        RefreshList();
    }

    private static TextBlock Label(string text) => new() { Text = text, Foreground = Muted, Margin = new Thickness(0, 4, 0, 3), FontSize = 11 };

    private static TextBox MakeField() => new()
    {
        Background = Field,
        Foreground = Ink,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x33, 0x48)),
        Padding = new Thickness(6, 4, 6, 4)
    };

    private static string ToLabel(SeriesSlot slot) =>
        $"{slot.Name}  ·  {slot.Start:hh\\:mm}  ·  {slot.PassesPerDay}×/día  ·  {slot.EpisodesPerPass} nuevos  ·  repite {slot.RepeatPassesPerDay}";

    private void RefreshList()
    {
        _list.ItemsSource = null;
        _list.ItemsSource = _slots.Select(ToLabel).ToList();
    }

    private void LoadSelected()
    {
        var slot = Selected();
        if (slot is null)
            return;
        _name.Text = slot.Name;
        _root.Text = slot.Root;
        _hour.Text = slot.Start.ToString(@"hh\:mm");
        _passes.Text = slot.PassesPerDay.ToString();
        _episodes.Text = slot.EpisodesPerPass.ToString();
        _repeatPasses.Text = slot.RepeatPassesPerDay.ToString();
    }

    private SeriesSlot? Selected() => _list.SelectedIndex >= 0 && _list.SelectedIndex < _slots.Count ? _slots[_list.SelectedIndex] : null;

    private void SaveSelected()
    {
        var index = _list.SelectedIndex;
        if (index < 0 || index >= _slots.Count)
        {
            MessageBox.Show(this, "Selecciona una serie en la lista.", "Series", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!TimeSpan.TryParseExact(_hour.Text.Trim(), ["h\\:mm", "hh\\:mm"], System.Globalization.CultureInfo.InvariantCulture, out var start))
        {
            MessageBox.Show(this, "Hora no válida. Usa HH:mm, por ejemplo 20:00.", "Series", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var passes = int.TryParse(_passes.Text.Trim(), out var parsedPasses) ? Math.Clamp(parsedPasses, 1, 12) : 2;
        var episodes = int.TryParse(_episodes.Text.Trim(), out var parsedEpisodes) ? Math.Clamp(parsedEpisodes, 1, 12) : 1;
        var repeats = int.TryParse(_repeatPasses.Text.Trim(), out var parsedRepeats) ? Math.Clamp(parsedRepeats, 0, Math.Max(0, passes - 1)) : Math.Min(1, Math.Max(0, passes - 1));
        var name = string.IsNullOrWhiteSpace(_name.Text) ? _slots[index].Name : _name.Text.Trim();
        var root = string.IsNullOrWhiteSpace(_root.Text) ? _slots[index].Root : _root.Text.Trim();
        _slots[index] = new SeriesSlot(name, root, start, passes, episodes, repeats > 0, repeats);
        RefreshList();
    }

    private void AddSeries()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Elige un episodio de la serie (solo para tomar la carpeta)",
            Filter = "Video|*.mkv;*.mp4;*.mov;*.avi;*.wmv;*.m4v;*.mpg;*.mpeg;*.ts;*.webm"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var folder = Path.GetDirectoryName(dialog.FileName);
        if (string.IsNullOrWhiteSpace(folder))
            return;
        var name = new DirectoryInfo(folder).Name;
        var existing = _slots.FindIndex(slot => string.Equals(slot.Root, folder, StringComparison.OrdinalIgnoreCase));
        var slot = new SeriesSlot(name, folder, new TimeSpan(20, 0, 0), 2, 1, true, 1);
        if (existing >= 0)
            _slots[existing] = slot;
        else
            _slots.Add(slot);
        RefreshList();
        _list.SelectedIndex = existing >= 0 ? existing : _slots.Count - 1;
        LoadSelected();
    }

    private void RemoveSelected()
    {
        var index = _list.SelectedIndex;
        if (index < 0 || index >= _slots.Count)
            return;
        _slots.RemoveAt(index);
        RefreshList();
    }

    private void Commit()
    {
        // Guardar solo la fila seleccionada; con la lista vacía se acepta sin cambios.
        if (_list.SelectedIndex >= 0 && _list.SelectedIndex < _slots.Count)
        {
            var before = _slots.Count;
            SaveSelected();
            if (_slots.Count < before)
                return;
        }
        Result = _slots.ToList();
        DialogResult = true;
    }
}
