using Playout.Core;
using Xunit;

namespace Playout.Core.Tests;

public class MixAndRepeatTests
{
    [Fact]
    public void Music_and_movies_interleave_when_mix_is_on()
    {
        var movies = Enumerable.Range(1, 6)
            .Select(index => new ScheduleClip($@"C:\pelis\P{index:00}.mkv", 3600))
            .ToList();
        var music = Enumerable.Range(1, 10)
            .Select(index => new ScheduleClip($@"C:\musica\M{index:00}.mp4", 240))
            .ToList();
        var slots = DayLoopPlanner.Build(
            movies,
            music,
            new DateTime(2026, 1, 1, 6, 0, 0),
            7,
            20,
            60,
            null,
            22,
            null,
            3,
            3,
            false,
            true);

        var first = slots.Where(slot => slot.Starts < new DateTime(2026, 1, 1, 20, 0, 0)).ToList();
        Assert.Contains(first, slot => slot.Kind == "Musical");
        Assert.Contains(first, slot => slot.Kind == "Película");
        var musicals = first.Count(slot => slot.Kind == "Musical");
        Assert.True(musicals > 1, $"solo {musicals} musicales antes del bloque");
    }

    [Fact]
    public void Same_episodes_repeat_in_every_pass_of_the_day()
    {
        var episodes = Enumerable.Range(1, 10)
            .Select(index => new ScheduleClip($@"C:\series\S\E{index:00}.mkv", 1800))
            .ToList();
        var run = new SeriesRun("S", episodes);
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
            2,
            1,
            true,
            false);

        var series = slots.Where(slot => slot.Kind == "Serie").ToList();
        var day1 = series.Where(slot => slot.Starts.Date == new DateTime(2026, 1, 1)).ToList();
        Assert.Equal(2, day1.Count);
        Assert.Equal(day1[0].Path, day1[1].Path);
        var day2 = series.Where(slot => slot.Starts.Date == new DateTime(2026, 1, 2)).ToList();
        Assert.Equal(2, day2.Count);
        Assert.NotEqual(day1[0].Path, day2[0].Path);
    }
}
