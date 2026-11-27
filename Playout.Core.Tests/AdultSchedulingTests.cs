using Playout.Core;
using Xunit;

namespace Playout.Core.Tests;

public class AdultSchedulingTests
{
    [Fact]
    public void Adult_movies_only_land_at_night()
    {
        var family = new ScheduleClip(@"C:\m\familia.mkv", 3600);
        var adult = new ScheduleClip(@"C:\m\adultos.mkv", 3600);
        var slots = DayLoopPlanner.Build(
            [family, adult],
            [],
            new DateTime(2026, 1, 1, 6, 0, 0),
            2,
            20,
            60,
            [adult.Path],
            22);

        Assert.NotEmpty(slots);
        var adultSlots = slots.Where(slot => slot.Path == adult.Path).ToList();
        Assert.NotEmpty(adultSlots);
        Assert.All(adultSlots, slot => Assert.True(slot.Starts.Hour >= 22 || slot.Starts.Hour < DayLoopPlanner.DayStartHour,
            $"Pelicula para mayores programada a las {slot.Starts:HH:mm}"));
        Assert.Contains(slots, slot => slot.Path == family.Path && slot.Starts.Hour is >= DayLoopPlanner.DayStartHour and < 22);
    }

    [Fact]
    public void Without_rule_the_same_movie_can_be_scheduled_in_the_day()
    {
        var family = new ScheduleClip(@"C:\m\familia.mkv", 3600);
        var adult = new ScheduleClip(@"C:\m\adultos.mkv", 3600);
        var slots = DayLoopPlanner.Build([family, adult], [], new DateTime(2026, 1, 1, 6, 0, 0), 2, 20, 60);

        Assert.Contains(slots, slot => slot.Path == adult.Path && slot.Starts.Hour is >= DayLoopPlanner.DayStartHour and < 22);
    }
}
