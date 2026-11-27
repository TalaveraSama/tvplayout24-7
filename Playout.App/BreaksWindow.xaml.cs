using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Playout.Core;

namespace Playout;

public partial class BreaksWindow : Window
{
    readonly AdBreakPlan _plan;

    public BreaksWindow(AdBreakPlan plan)
    {
        InitializeComponent();
        _plan = plan;
        plan.Spots ??= [];
        plan.Times ??= [];
        RandomBox.IsChecked = plan.RandomEnabled;
        EveryBox.Text = AdBreakPlanner.ClampMinutes(plan.EveryMinutes).ToString(CultureInfo.InvariantCulture);
        RandomCountBox.Text = AdBreakPlanner.ClampSpots(plan.RandomSpots).ToString(CultureInfo.InvariantCulture);
        RandomSecondsBox.Text = AdBreakPlanner.ClampSeconds(plan.RandomSeconds).ToString(CultureInfo.InvariantCulture);
        ScheduleBox.IsChecked = plan.ScheduleEnabled;
        ScheduleCountBox.Text = AdBreakPlanner.ClampSpots(plan.ScheduleSpots).ToString(CultureInfo.InvariantCulture);
        ScheduleSecondsBox.Text = AdBreakPlanner.ClampSeconds(plan.ScheduleSeconds).ToString(CultureInfo.InvariantCulture);
        TimesBox.Text = string.Join(Environment.NewLine, plan.Times);
        BindSpots();
    }

    void BindSpots()
    {
        SpotList.ItemsSource = null;
        SpotList.ItemsSource = _plan.Spots;
    }

    void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Video y audio|*.mp4;*.mov;*.mxf;*.mkv;*.avi;*.wmv;*.mpg;*.mpeg;*.mp3;*.wav|Todos|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
            return;
        foreach (var file in dialog.FileNames)
        {
            _plan.Spots.Add(new AdSpot
            {
                Title = Path.GetFileNameWithoutExtension(file),
                Path = file
            });
        }
        BindSpots();
    }

    void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (SpotList.SelectedItem is not AdSpot spot)
            return;
        _plan.Spots.Remove(spot);
        BindSpots();
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        _plan.RandomEnabled = RandomBox.IsChecked == true;
        _plan.EveryMinutes = Read(EveryBox.Text, 15, AdBreakPlanner.ClampMinutes);
        _plan.RandomSpots = Read(RandomCountBox.Text, 3, AdBreakPlanner.ClampSpots);
        _plan.RandomSeconds = Read(RandomSecondsBox.Text, 90, AdBreakPlanner.ClampSeconds);
        _plan.ScheduleEnabled = ScheduleBox.IsChecked == true;
        _plan.ScheduleSpots = Read(ScheduleCountBox.Text, 4, AdBreakPlanner.ClampSpots);
        _plan.ScheduleSeconds = Read(ScheduleSecondsBox.Text, 120, AdBreakPlanner.ClampSeconds);
        _plan.Times = TimesBox.Text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => AdBreakPlanner.TryTime(line, out _))
            .Select(line =>
            {
                AdBreakPlanner.TryTime(line, out var clock);
                return clock.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            })
            .Distinct()
            .ToList();
        DialogResult = true;
    }

    static int Read(string text, int fallback, Func<int, int> clamp)
    {
        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? clamp(value)
            : clamp(fallback);
    }
}
