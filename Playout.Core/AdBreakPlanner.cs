using System.Globalization;

namespace Playout.Core;

public sealed class AdSpot
{
    public string Title { get; set; } = "";
    public string Path { get; set; } = "";
    public double Seconds { get; set; }
}

public sealed class AdBreakPlan
{
    public bool RandomEnabled { get; set; }
    public int EveryMinutes { get; set; } = 15;
    public int RandomSpots { get; set; } = 3;
    public int RandomSeconds { get; set; } = 90;
    public bool ScheduleEnabled { get; set; }
    public int ScheduleSpots { get; set; } = 4;
    public int ScheduleSeconds { get; set; } = 120;
    public List<string> Times { get; set; } = [];
    public List<AdSpot> Spots { get; set; } = [];
}

public static class AdBreakPlanner
{
    public static int ClampMinutes(int value) => Math.Clamp(value, 1, 180);
    public static int ClampSpots(int value) => Math.Clamp(value, 1, 20);
    public static int ClampSeconds(int value) => Math.Clamp(value, 10, 600);

    public static bool TryTime(string text, out TimeSpan clock)
    {
        clock = default;
        if (!TimeSpan.TryParseExact(text.Trim(), ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var parsed))
            return false;
        if (parsed < TimeSpan.Zero || parsed >= TimeSpan.FromDays(1))
            return false;
        clock = new TimeSpan(parsed.Hours, parsed.Minutes, 0);
        return true;
    }

    public static string SlotKey(DateTime slot) => slot.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string? DueSlot(DateTime now, IEnumerable<string> times, string? firedKey)
    {
        foreach (var time in times)
        {
            if (!TryTime(time, out var clock))
                continue;
            var slot = now.Date.Add(clock);
            if (now < slot || (now - slot).TotalSeconds >= 60)
                continue;
            var key = SlotKey(slot);
            if (firedKey == key)
                continue;
            return key;
        }
        return null;
    }

    public static string NextClock(DateTime now, IEnumerable<string> times)
    {
        DateTime? next = null;
        foreach (var time in times)
        {
            if (!TryTime(time, out var clock))
                continue;
            var slot = now.Date.Add(clock);
            if (slot <= now)
                slot = slot.AddDays(1);
            if (next is null || slot < next)
                next = slot;
        }
        return next is null ? "" : next.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    public static IReadOnlyList<AdSpot> BuildPod(IReadOnlyList<AdSpot> pool, int count, int maxSeconds, Random random, List<int> bag)
    {
        var ready = new List<AdSpot>();
        foreach (var spot in pool)
        {
            if (!string.IsNullOrWhiteSpace(spot.Path))
                ready.Add(spot);
        }
        count = ClampSpots(count);
        maxSeconds = ClampSeconds(maxSeconds);
        if (ready.Count == 0)
            return [];

        var picked = new List<AdSpot>();
        double used = 0;
        var guard = ready.Count * 4;
        while (picked.Count < count && guard-- > 0)
        {
            if (bag.Count == 0)
                Refill(bag, ready.Count, random);
            var index = bag[0];
            bag.RemoveAt(0);
            if (index < 0 || index >= ready.Count)
                continue;
            var spot = ready[index];
            if (picked.Exists(item => item.Path == spot.Path) && ready.Count > picked.Count)
                continue;
            if (picked.Count > 0 && spot.Seconds > 0 && used + spot.Seconds > maxSeconds)
                continue;
            picked.Add(spot);
            if (spot.Seconds > 0)
                used += spot.Seconds;
            if (used >= maxSeconds)
                break;
        }
        return picked;
    }

    private static void Refill(List<int> bag, int count, Random random)
    {
        var order = new List<int>(count);
        for (var i = 0; i < count; i++)
            order.Add(i);
        for (var i = order.Count - 1; i > 0; i--)
        {
            var swap = random.Next(i + 1);
            (order[i], order[swap]) = (order[swap], order[i]);
        }
        bag.AddRange(order);
    }
}
