using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using Playout.Core;

namespace Playout;

/// <summary>
/// Ventana profesional de programación: anclas fijas (series, live, cortes) + relleno automático.
/// </summary>
public sealed class ScheduleWindow : Window
{
    private static readonly SolidColorBrush Ink = new(Color.FromRgb(0xE7, 0xED, 0xF7));
    private static readonly SolidColorBrush Muted = new(Color.FromRgb(0x9A, 0xA6, 0xB8));
    private static readonly SolidColorBrush Accent = new(Color.FromRgb(0x4F, 0x8E, 0xF7));
    private static readonly SolidColorBrush Field = new(Color.FromRgb(0x1C, 0x20, 0x30));
    private static readonly SolidColorBrush Success = new(Color.FromRgb(0x22, 0xC5, 0x5E));
    private static readonly SolidColorBrush Danger = new(Color.FromRgb(0xEF, 0x44, 0x44));

    private readonly ObservableCollection<FixedSlot> _slots = new();
    private readonly ListBox _list;
    private readonly ComboBox _kind = MakeCombo();
    private readonly TextBox _name = MakeField();
    private readonly TextBox _hour = MakeField();
    private readonly TextBox _duration = MakeField();
    private readonly TextBox _passes = MakeField();
    private readonly TextBox _episodes = MakeField();
    private readonly CheckBox _isFixed = new() { Content = "Ancla fija (no relleno)", Margin = new Thickness(0, 4, 0, 4), Foreground = Ink };
    private readonly Button _saveBtn = MakeBtn("Guardar cambios", Accent);
    private readonly Button _addBtn = MakeBtn("Agregar ancla", Success);
    private readonly Button _removeBtn = MakeBtn("Quitar", Danger);

    public List<FixedSlot>? Result { get; private set; }

    public ScheduleWindow(IEnumerable<FixedSlot> current)
    {
        Title = "Programación profesional";
        Width = 720;
        Height = 580;
        MinHeight = 500;
        Background = new SolidColorBrush(Color.FromRgb(0x11, 0x16, 0x1E));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _slots = new ObservableCollection<FixedSlot>(current);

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
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(body);

        // Left: list
        var left = new StackPanel();
        Grid.SetColumn(left, 0);
        left.Children.Add(new TextBlock { Text = "Anclas del día", Foreground = Accent, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        _list = new ListBox
        {
            Background = Field,
            Foreground = Ink,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x33, 0x48)),
            Height = 380,
            ItemsSource = _slots
        };
        _list.ItemTemplate = CreateItemTemplate();
        _list.SelectionChanged += (_, _) => LoadSelected();
        left.Children.Add(_list);
        var addRemove = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _addBtn.Click += (_, _) => AddSlot();
        _removeBtn.Click += (_, _) => RemoveSelected();
        addRemove.Children.Add(_addBtn);
        addRemove.Children.Add(_removeBtn);
        left.Children.Add(addRemove);

        // Right: editor
        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        right.Children.Add(new TextBlock { Text = "Detalle de la ancla", Foreground = Accent, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        right.Children.Add(Label("Tipo"));
        _kind.ItemsSource = new[] { "Serie", "Película", "Live", "Corte", "Musical" };
        _kind.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => UpdateFieldsVisibility();
        right.Children.Add(_kind);
        right.Children.Add(Label("Nombre / ID"));
        right.Children.Add(_name);
        right.Children.Add(Label("Hora (HH:mm)"));
        right.Children.Add(_hour);
        right.Children.Add(Label("Duración (segundos) — vacío = real del clip"));
        right.Children.Add(_duration);
        right.Children.Add(Label("Pases por día (reemisión)"));
        right.Children.Add(_passes);
        right.Children.Add(Label("Episodios por pase (solo Series)"));
        right.Children.Add(_episodes);
        right.Children.Add(_isFixed);
        _saveBtn.Click += (_, _) => SaveSelected();
        right.Children.Add(_saveBtn);
        right.Children.Add(new TextBlock
        {
            Text = "• Serie: avanza 1 episodio/día; PassesPerDay = reemisiones (mismo ep).\n• Película/Live/Musical: evento único o fijo.\n• Corte: duración fija sin clip; se usa para tandas.\n• Ancla fija = hora exacta; si no está marcado, entra en relleno automático.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 11
        });

        UpdateFieldsVisibility();
        RefreshList();
    }

    private static DataTemplate CreateItemTemplate()
    {
        var template = new DataTemplate();
        var factory = new FrameworkElementFactory(typeof(StackPanel));
        factory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var textFactory = new FrameworkElementFactory(typeof(TextBlock));
        textFactory.SetValue(TextBlock.TextProperty, new Binding("Display"));
        textFactory.SetValue(TextBlock.ForegroundProperty, Ink);
        textFactory.SetValue(TextBlock.FontSizeProperty, 11.0);
        factory.AppendChild(textFactory);
        template.VisualTree = factory;
        return template;
    }

    private static TextBlock Label(string text) => new() { Text = text, Foreground = Muted, Margin = new Thickness(0, 6, 0, 3), FontSize = 11 };

    private static TextBox MakeField() => new()
    {
        Background = Field,
        Foreground = Ink,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x33, 0x48)),
        Padding = new Thickness(6, 4, 6, 4),
        Margin = new Thickness(0, 0, 0, 6)
    };

    private static ComboBox MakeCombo() => new()
    {
        Background = Field,
        Foreground = Ink,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x33, 0x48)),
        Margin = new Thickness(0, 0, 0, 6)
    };

    private static Button MakeBtn(string content, SolidColorBrush bg) => new()
    {
        Content = content,
        Padding = new Thickness(12, 6, 12, 6),
        Margin = new Thickness(0, 0, 8, 0),
        Background = bg,
        Foreground = Ink
    };

    private void UpdateFieldsVisibility()
    {
        var isSeries = _kind.SelectedItem as string == "Serie";
        _passes.Visibility = isSeries ? Visibility.Visible : Visibility.Collapsed;
        _episodes.Visibility = isSeries ? Visibility.Visible : Visibility.Collapsed;
        // find labels by walking visual tree or just show all; simplified:
        _duration.Visibility = isSeries ? Visibility.Visible : Visibility.Visible;
    }

    private void RefreshList()
    {
        _list.Items.Refresh();
    }

    private void LoadSelected()
    {
        if (_list.SelectedItem is not FixedSlot slot) return;
        _kind.SelectedItem = slot.Kind;
        _name.Text = slot.Name;
        _hour.Text = slot.Start.ToString(@"hh\:mm");
        _duration.Text = slot.DurationSeconds?.ToString() ?? "";
        _passes.Text = slot.PassesPerDay.ToString();
        _episodes.Text = slot.EpisodesPerPass.ToString();
        _isFixed.IsChecked = slot.IsFixed;
    }

    private FixedSlot? Selected() => _list.SelectedItem as FixedSlot;

    private void SaveSelected()
    {
        var slot = Selected();
        if (slot == null)
        {
            MessageBox.Show(this, "Selecciona una ancla en la lista.", "Programación", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!TimeSpan.TryParseExact(_hour.Text.Trim(), ["h\\:mm", "hh\\:mm"], System.Globalization.CultureInfo.InvariantCulture, out var start))
        {
            MessageBox.Show(this, "Hora no válida. Usa HH:mm, por ejemplo 20:00.", "Programación", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var passes = int.TryParse(_passes.Text.Trim(), out var p) ? Math.Clamp(p, 1, 12) : 1;
        var episodes = int.TryParse(_episodes.Text.Trim(), out var ep) ? Math.Clamp(ep, 1, 12) : 1;
        var dur = int.TryParse(_duration.Text.Trim(), out var d) ? d : (int?)null;
        var name = string.IsNullOrWhiteSpace(_name.Text) ? slot.Name : _name.Text.Trim();
        var kind = _kind.SelectedItem as string ?? "Serie";

        var idx = _slots.IndexOf(slot);
        _slots[idx] = new FixedSlot(name, kind, start, dur, slot.RootPath, passes, episodes, _isFixed.IsChecked == true);
        RefreshList();
    }

    private void AddSlot()
    {
        var slot = new FixedSlot("Nueva ancla", "Serie", new TimeSpan(20, 0, 0), 1800, "", 1, 1, true);
        _slots.Add(slot);
        _list.SelectedItem = slot;
        LoadSelected();
    }

    private void RemoveSelected()
    {
        var slot = Selected();
        if (slot == null) return;
        _slots.Remove(slot);
    }

    private void Commit()
    {
        Result = _slots.ToList();
        DialogResult = true;
    }
}

// Extension para FixedSlot display
public static class FixedSlotExtensions
{
    public static string Display(this FixedSlot s) =>
        $"{s.Start:hh\\:mm}  ·  {s.Kind,-8}  ·  {s.Name}  ·  {s.PassesPerDay}×/día  ·  {(s.DurationSeconds?.ToString() ?? "auto")}s  ·  {(s.IsFixed ? "Fija" : "Relleno")}";
}