using System.Collections.Generic;
using System.Linq;
using Xunit;
using Playout.Core;

namespace Playout.Core.Tests;

public class ProfessionalSchedulerTests
{
    [Fact]
    public void Fixed_slots_emit_at_exact_time()
    {
        var fixedSlots = new List<FixedSlot>
        {
            new("Noticiero", "Serie", new TimeSpan(20, 0, 0), 1800, @"C:\n", 1, 1),
        };
        var seriesRuns = new List<SeriesRun>
        {
            new("Noticiero", new[] { new ScheduleClip(@"C:\n\ep1.mkv", 1800) }, @"C:\n")
        };
        var origin = new DateTime(2026, 1, 1, 6, 0, 0);
        var result = ProfessionalScheduler.Build([], [], [], seriesRuns, fixedSlots, origin, 1, null);

        var noticiero = result.FirstOrDefault(r => r.Kind == "Serie");
        Assert.NotNull(noticiero);
        Assert.Equal(new TimeSpan(20, 0, 0), noticiero.StartsAt.TimeOfDay);
        Assert.Equal(1800, noticiero.DurationSeconds);
    }

    [Fact]
    public void Gap_before_fixed_is_filled_with_movies()
    {
        var movies = Enumerable.Range(1, 3)
            .Select(i => new ScheduleClip($@"C:\m\m{i}.mkv", 3600))
            .ToList();
        var fixedSlots = new List<FixedSlot>
        {
            new("Serie 20h", "Serie", new TimeSpan(20, 0, 0), 1800, @"C:\s", 1, 1),
        };
        var origin = new DateTime(2026, 1, 1, 6, 0, 0);
        var result = ProfessionalScheduler.Build(movies, [], [], [], fixedSlots, origin, 1, null);

        var before20 = result.Where(r => r.StartsAt.TimeOfDay < new TimeSpan(20, 0, 0) && r.SourceKind == "FillerMovie").ToList();
        Assert.True(before20.Count >= 1);
    }

    [Fact]
    public void Commercials_inserted_in_gaps()
    {
        var commercials = new List<ScheduleClip> { new(@"C:\ads\spot1.mkv", 30) };
        var fixedSlots = new List<FixedSlot>
        {
            new("Programa A", "Serie", new TimeSpan(20, 0, 0), 1800, @"C:\a", 1, 1),
            new("Programa B", "Serie", new TimeSpan(22, 0, 0), 1800, @"C:\b", 1, 1),
        };
        var origin = new DateTime(2026, 1, 1, 6, 0, 0);
        var result = ProfessionalScheduler.Build([], [], commercials, [], fixedSlots, origin, 1, null);

        var commercialsInResult = result.Where(r => r.SourceKind == "FillerCommercial").ToList();
        Assert.True(commercialsInResult.Count >= 1);
    }

    [Fact]
    public void Series_passes_per_day_repeat_same_episode()
    {
        var seriesRuns = new List<SeriesRun>
        {
            new("Betty", new[] { new ScheduleClip(@"C:\b\ep1.mkv", 1800), new ScheduleClip(@"C:\b\ep2.mkv", 1800) }, @"C:\b")
        };
        var fixedSlots = new List<FixedSlot>
        {
            new("Betty", "Serie", new TimeSpan(20, 0, 0), 1800, @"C:\b", 2, 1),
        };
        // 2 días = 4 pases (2 por día): 20:00 y 08:00 cada día (orden cronológico)
        var origin = new DateTime(2026, 1, 1, 6, 0, 0);
        var cursor = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = ProfessionalScheduler.Build([], [], [], seriesRuns, fixedSlots, origin, 2, cursor);

        var bettySlots = result.Where(r => r.Kind == "Serie")
                               .OrderBy(r => r.StartsAt).ToList();
        Assert.Equal(4, bettySlots.Count); // 2 días × 2 pases
        // Los pases se distribuyen cada 12h desde 06:00: 20:00 y 08:00 en orden cronológico
        Assert.Equal(new TimeSpan(20, 0, 0), bettySlots[0].StartsAt.TimeOfDay); // Día 1 20:00
        Assert.Equal(new TimeSpan(8, 0, 0), bettySlots[1].StartsAt.TimeOfDay);  // Día 2 08:00
        Assert.Equal(new TimeSpan(20, 0, 0), bettySlots[2].StartsAt.TimeOfDay); // Día 2 20:00
        Assert.Equal(new TimeSpan(8, 0, 0), bettySlots[3].StartsAt.TimeOfDay);  // Día 3 08:00
        // Episodios avanzan por día: día 1 = ep1, día 2 = ep2
        Assert.Contains("ep1", bettySlots[0].Path);
        Assert.Contains("ep1", bettySlots[1].Path); // reemisión día 2 08:00
        Assert.Contains("ep2", bettySlots[2].Path);
        Assert.Contains("ep2", bettySlots[3].Path); // reemisión día 3 08:00
    }

    [Fact]
    public void Series_advances_one_episode_per_day()
    {
        var episodes = Enumerable.Range(1, 5)
            .Select(i => new ScheduleClip($@"C:\b\ep{i}.mkv", 1800))
            .ToList();
        var seriesRuns = new List<SeriesRun> { new("Betty", episodes, @"C:\b") };
        var fixedSlots = new List<FixedSlot>
        {
            new("Betty", "Serie", new TimeSpan(20, 0, 0), 1800, @"C:\b", 1, 1),
        };
        var origin = new DateTime(2026, 1, 1, 6, 0, 0);
        var cursor = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var day1 = ProfessionalScheduler.Build([], [], [], seriesRuns, fixedSlots, origin, 1, cursor);
        var day1Ep = day1.First(r => r.Kind == "Serie").Path;
        Assert.Equal(@"C:\b\ep1.mkv", day1Ep);

        var day2 = ProfessionalScheduler.Build([], [], [], seriesRuns, fixedSlots, origin.AddDays(1), 1, cursor);
        var day2Ep = day2.First(r => r.Kind == "Serie").Path;
        Assert.Equal(@"C:\b\ep2.mkv", day2Ep);
    }

    [Fact]
    public void Music_window_fills_with_music()
    {
        var music = Enumerable.Range(1, 3)
            .Select(i => new ScheduleClip($@"C:\mu\m{i}.mp3", 180))
            .ToList();
        var fixedSlots = new List<FixedSlot>
        {
            new("Bloque musical", "Musical", new TimeSpan(20, 0, 0), 3600, @"C:\mu", 1, 1),
        };
        var origin = new DateTime(2026, 1, 1, 6, 0, 0);
        var result = ProfessionalScheduler.Build([], music, [], [], fixedSlots, origin, 1, null, mixMusic: false, musicBlockMinutes: 60, musicHour: 20);

        var musicSlots = result.Where(r => r.SourceKind == "FillerMusic" || r.Kind == "Musical").ToList();
        Assert.True(musicSlots.Count >= 1);
    }
}