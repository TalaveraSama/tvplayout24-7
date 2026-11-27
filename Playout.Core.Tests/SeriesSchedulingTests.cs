using Playout.Core;
using Xunit;

namespace Playout.Core.Tests;

public class SeriesSchedulingTests
{
    static List<ScheduleClip> Episodes(int count) =>
        Enumerable.Range(1, count)
            .Select(index => new ScheduleClip($@"C:\series\Mi Serie\E{index:00}.mkv", 1800))
            .ToList();

    [Fact]
    public void Series_runs_three_blocks_of_three_episodes_every_day()
    {
        var run = new SeriesRun("Mi Serie", Episodes(9));
        var slots = DayLoopPlanner.Build(
            [],
            [],
            new DateTime(2026, 1, 1, 6, 0, 0),
            7,
            20,
            60,
            null,
            22,
            [run],
            3,
            3);

        var series = slots.Where(slot => slot.Kind == "Serie").ToList();
        Assert.Equal(63, series.Count);
        var days = series.GroupBy(slot => slot.Starts.Date).ToList();
        Assert.Equal(7, days.Count);
        Assert.All(days, day => Assert.Equal(9, day.Count()));
        var firstDay = days.First().ToList();
        Assert.Equal(3, firstDay.GroupBy(slot => slot.Starts.Hour / 8).Count());
        Assert.Equal(3, firstDay.GroupBy(slot => slot.Starts.Hour / 8).First().Count());
    }

    [Fact]
    public void Episodes_advance_across_days()
    {
        var run = new SeriesRun("Mi Serie", Episodes(12));
        var slots = DayLoopPlanner.Build(
            [],
            [],
            new DateTime(2026, 1, 1, 6, 0, 0),
            7,
            20,
            60,
            null,
            22,
            [run],
            3,
            3);

        var series = slots.Where(slot => slot.Kind == "Serie").ToList();
        Assert.Equal(63, series.Count);
        Assert.Equal("E10.mkv", Path.GetFileName(series[9].Path));
        Assert.Equal("E01.mkv", Path.GetFileName(series[12].Path));
    }

    [Fact]
    public void Cursors_continue_series_across_rebuilds()
    {
        var episodes = Enumerable.Range(1, 12)
            .Select(index => new ScheduleClip($@"C:\series\S\E{index:00}.mkv", 1800))
            .ToList();
        var run = new SeriesRun("S", episodes);
        var cursors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var first = DayLoopPlanner.Build(
            [], [], new DateTime(2026, 1, 1, 6, 0, 0), 7, 20, 60, null, 22,
            [run], 3, 3, false, false, cursors);
        var firstEpisode = first.First(slot => slot.Kind == "Serie").Path;
        var second = DayLoopPlanner.Build(
            [], [], new DateTime(2026, 1, 8, 6, 0, 0), 7, 20, 60, null, 22,
            [run], 3, 3, false, false, cursors);
        var secondEpisode = second.First(slot => slot.Kind == "Serie").Path;
        Assert.NotEqual(firstEpisode, secondEpisode);
        Assert.Equal(63, first.Count(slot => slot.Kind == "Serie"));
        Assert.Equal(63, second.Count(slot => slot.Kind == "Serie"));
    }

    [Fact]
    public void SeriesSlots_keep_fixed_times_and_continue_until_done()
    {
        var episodes = Enumerable.Range(1, 5)
            .Select(index => new ScheduleClip($@"C:\s\E{index:00}.mkv", 1800))
            .ToList();
        var run = new SeriesRun("Betty", episodes, @"C:\s");
        var slot = new SeriesSlot("Betty", @"C:\s", new TimeSpan(20, 0, 0), 2, 1);
        var cursors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var slots = DayLoopPlanner.Build(
            [], [], new DateTime(2026, 1, 1, 6, 0, 0), 7, 20, 60, null, 22,
            [run], 3, 3, false, false, cursors, [slot]);
        var seriesSlots = slots.Where(item => item.Kind == "Serie").ToList();
        Assert.Equal(10, seriesSlots.Count);
        Assert.Equal(new TimeSpan(8, 0, 0), seriesSlots[0].Starts.TimeOfDay);
        Assert.Equal(new TimeSpan(20, 0, 0), seriesSlots[1].Starts.TimeOfDay);
        Assert.Equal(@"C:\s\E01.mkv", seriesSlots[0].Path);
        Assert.Equal(@"C:\s\E01.mkv", seriesSlots[1].Path);
        Assert.Equal(@"C:\s\E02.mkv", seriesSlots[2].Path);
        Assert.Equal(@"C:\s\E05.mkv", seriesSlots[8].Path);
    }

    [Fact]
    public void SeriesSlots_continue_across_rebuilds()
    {
        var episodes = Enumerable.Range(1, 10)
            .Select(index => new ScheduleClip($@"C:\s\E{index:00}.mkv", 1800))
            .ToList();
        var run = new SeriesRun("Betty", episodes, @"C:\s");
        var slot = new SeriesSlot("Betty", @"C:\s", new TimeSpan(20, 0, 0), 1, 1);
        var cursors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var first = DayLoopPlanner.Build([], [], new DateTime(2026, 1, 1, 6, 0, 0), 7, 20, 60, null, 22,
            [run], 3, 3, false, false, cursors, [slot]);
        var second = DayLoopPlanner.Build([], [], new DateTime(2026, 1, 8, 6, 0, 0), 7, 20, 60, null, 22,
            [run], 3, 3, false, false, cursors, [slot]);
        var firstEpisodes = first.Where(item => item.Kind == "Serie").Select(item => item.Path).ToList();
        var secondEpisodes = second.Where(item => item.Kind == "Serie").Select(item => item.Path).ToList();
        Assert.Equal(7, firstEpisodes.Count);
        Assert.Equal(3, secondEpisodes.Count);
        Assert.DoesNotContain(firstEpisodes, secondEpisodes.Contains);
        Assert.Equal(@"C:\s\E01.mkv", firstEpisodes[0]);
        Assert.Equal(@"C:\s\E08.mkv", secondEpisodes[0]);
    }

    [Fact]
    public void Double_episode_pass_advances_two_new_episodes_each_day()
    {
        var run = new SeriesRun("Betty", Episodes(7), @"C:\\series\\Mi Serie");
        var slot = new SeriesSlot("Betty", @"C:\\series\\Mi Serie", new TimeSpan(20, 0, 0), 1, 2);
        var cursors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var slots = DayLoopPlanner.Build([], [], new DateTime(2026, 1, 1, 6, 0, 0), 3, 20, 60, null, 22,
            [run], 1, 2, false, false, cursors, [slot]);
        var series = slots.Where(item => item.Kind == "Serie").OrderBy(item => item.Starts).ToList();

        Assert.Equal(6, series.Count);
        Assert.Equal(new[] { "E01.mkv", "E02.mkv", "E03.mkv", "E04.mkv", "E05.mkv", "E06.mkv" },
            series.Select(item => Path.GetFileName(item.Path)));
        Assert.Equal(6, cursors["Betty"]);
    }

    [Fact]
    public void Double_pass_repeats_first_daily_episode_then_advances_next_day()
    {
        var run = new SeriesRun("Betty", Episodes(4), @"C:\\series\\Mi Serie");
        var slot = new SeriesSlot("Betty", @"C:\\series\\Mi Serie", new TimeSpan(20, 0, 0), 2, 1, true, 1);
        var cursors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var slots = DayLoopPlanner.Build([], [], new DateTime(2026, 1, 1, 6, 0, 0), 3, 20, 60, null, 22,
            [run], 2, 1, false, false, cursors, [slot]);
        var series = slots.Where(item => item.Kind == "Serie").OrderBy(item => item.Starts).ToList();

        Assert.Equal(6, series.Count);
        Assert.Equal("E01.mkv", Path.GetFileName(series[0].Path));
        Assert.Equal("E01.mkv", Path.GetFileName(series[1].Path));
        Assert.Equal("E02.mkv", Path.GetFileName(series[2].Path));
        Assert.Equal("E02.mkv", Path.GetFileName(series[3].Path));
        Assert.Equal(3, cursors["Betty"]);
    }

    [Fact]
    public void Series_ends_when_last_episode_is_scheduled_without_wrapping_to_episode_one()
    {
        var run = new SeriesRun("Betty", Episodes(2), @"C:\\series\\Mi Serie");
        var slot = new SeriesSlot("Betty", @"C:\\series\\Mi Serie", new TimeSpan(20, 0, 0), 1, 1);
        var cursors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var slots = DayLoopPlanner.Build([], [], new DateTime(2026, 1, 1, 6, 0, 0), 5, 20, 60, null, 22,
            [run], 1, 1, false, false, cursors, [slot]);
        var series = slots.Where(item => item.Kind == "Serie").ToList();

        Assert.Equal(2, series.Count);
        Assert.Equal(new[] { "E01.mkv", "E02.mkv" }, series.Select(item => Path.GetFileName(item.Path)));
        Assert.Equal(2, cursors["Betty"]);
    }

    [Fact]
    public void Multiple_series_in_same_root_are_all_scheduled_from_their_own_folders()
    {
        var first = new SeriesRun("Betty", Episodes(2), @"C:\\series\\Betty");
        var secondEpisodes = Enumerable.Range(1, 2)
            .Select(index => new ScheduleClip($@"C:\\series\\YoSoyBetty\\E{index:00}.mkv", 1800))
            .ToList();
        var second = new SeriesRun("YoSoyBetty", secondEpisodes, @"C:\\series\\YoSoyBetty");
        var configured = new[]
        {
            new SeriesSlot("Betty", @"C:\\series\\Betty", new TimeSpan(20, 0, 0), 1, 1),
            new SeriesSlot("YoSoyBetty", @"C:\\series\\YoSoyBetty", new TimeSpan(21, 0, 0), 1, 1)
        };

        var result = DayLoopPlanner.Build([new ScheduleClip(@"C:\\movies\\filler.mkv", 7200)], [],
            new DateTime(2026, 1, 1, 6, 0, 0), 1, 20, 60, null, 22, [first, second], 1, 1,
            false, false, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), configured);
        var scheduledSeries = result.Where(slot => slot.Kind == "Serie").ToList();

        Assert.Contains(scheduledSeries, slot => slot.Path.EndsWith(@"Betty\\E01.mkv", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(scheduledSeries, slot => slot.Path.EndsWith(@"YoSoyBetty\\E01.mkv", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new TimeSpan(20, 0, 0), scheduledSeries[0].Starts.TimeOfDay);
        Assert.Equal(new TimeSpan(21, 0, 0), scheduledSeries[1].Starts.TimeOfDay);
    }

    [Fact]
    public void Series_slot_survives_a_session_json_round_trip()
    {
        var original = new SeriesSlot("Betty", @"C:\series\Betty", new TimeSpan(20, 30, 0), 2, 1, true, 1);

        var json = System.Text.Json.JsonSerializer.Serialize(new List<SeriesSlot> { original });
        var restored = System.Text.Json.JsonSerializer.Deserialize<List<SeriesSlot>>(json);

        Assert.NotNull(restored);
        var slot = Assert.Single(restored!);
        Assert.Equal(original.Name, slot.Name);
        Assert.Equal(original.Root, slot.Root);
        Assert.Equal(original.Start, slot.Start);
        Assert.Equal(2, slot.PassesPerDay);
        Assert.Equal(1, slot.EpisodesPerPass);
        Assert.True(slot.RepeatSameDay);
        Assert.Equal(1, slot.RepeatPassesPerDay);
    }

    [Fact]
    public void One_year_plan_builds_without_truncating()
    {
        var run = new SeriesRun("Mi Serie", Episodes(12));
        var movies = Enumerable.Range(1, 30)
            .Select(index => new ScheduleClip($@"C:\pelis\P{index:00}.mkv", 5400))
            .ToList();
        var slots = DayLoopPlanner.Build(
            movies,
            [],
            new DateTime(2026, 1, 1, 6, 0, 0),
            365,
            20,
            60,
            null,
            22,
            [run],
            3,
            3);

        Assert.Equal(365 * 9, slots.Count(slot => slot.Kind == "Serie"));
        Assert.True(slots.Count > 4000, $"solo {slots.Count} eventos");
        Assert.True(slots.Select(slot => slot.Starts.Date).Distinct().Count() >= 365);
    }
}
