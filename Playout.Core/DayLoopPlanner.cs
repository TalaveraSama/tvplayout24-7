using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playout.Core;

public sealed record ScheduleClip(string Path, double Seconds);
public sealed record SeriesRun(string Name, IReadOnlyList<ScheduleClip> Episodes, string Root = "");
public sealed record SeriesSlot(string Name, string Root, TimeSpan Start, int PassesPerDay, int EpisodesPerPass, bool RepeatSameDay = false, int RepeatPassesPerDay = 1);
public sealed record ScheduleSlot(string Path, string Kind, DateTime Starts, double OutSeconds, string Line = "", double InSeconds = 0, string SeriesName = "", int EpisodeNumber = 0, string EpisodeTitle = "");

public static class DayLoopPlanner
{
    public static readonly int[] AllowedDays = [7, 15, 30];
    public const int DayStartHour = 6;
    const double MinMovieGapSeconds = 900;

    public static int ClampDays(int days)
    {
        if (days <= 0 || days > 30) return 7;
        return AllowedDays.Contains(days) ? days : AllowedDays.OrderBy(value => Math.Abs(value - days)).First();
    }

    public static DateTime NextOrigin(DateTime now)
    {
        var candidate = now.Date.AddHours(DayStartHour);
        return now < candidate ? candidate : candidate.AddDays(1);
    }

    public static string WeekLabel(DateTime date) => "Lo más pegado " + date.ToString("dddd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Hora corta que se muestra junto a cada programa en la parrilla.</summary>
    public static string ClockLabel(DateTime starts) => starts.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    public static IReadOnlyList<ScheduleClip> OrderByChart(IEnumerable<ScheduleClip> clips, IReadOnlyList<string> chart)
    {
        var items = clips.ToList();
        return items.OrderBy(clip =>
        {
            var name = Normalize(System.IO.Path.GetFileNameWithoutExtension(clip.Path));
            var index = chart.Select((value, position) => (value, position)).FirstOrDefault(item => name.Contains(Normalize(item.value), StringComparison.OrdinalIgnoreCase));
            return index.position;
        }).ToList();
    }

    public static DateTime NextOrigin(DateTime now, int hour)
    {
        var candidate = now.Date.AddHours(Math.Clamp(hour, 0, 23));
        return now < candidate ? candidate : candidate.AddDays(1);
    }

    public static List<ScheduleSlot> Build(
        IReadOnlyList<ScheduleClip> movies,
        IReadOnlyList<ScheduleClip> music,
        DateTime origin,
        int days,
        int musicHour,
        int musicBlockMinutes,
        IReadOnlyCollection<string>? adultOnly = null,
        int adultStartHour = 22,
        IReadOnlyList<SeriesRun>? series = null,
        int seriesPasses = 3,
        int seriesEpisodes = 3,
        bool seriesRepeatInDay = false,
        bool mixMusic = false,
        IDictionary<string, int>? seriesCursors = null,
        IReadOnlyList<SeriesSlot>? seriesSlots = null)
    {
        days = Math.Clamp(days, 1, 400);
        musicHour = Math.Clamp(musicHour, 0, 23);
        adultStartHour = Math.Clamp(adultStartHour, 0, 23);
        seriesPasses = Math.Clamp(seriesPasses, 1, 12);
        seriesEpisodes = Math.Clamp(seriesEpisodes, 1, 12);
        var cursors = seriesCursors is null
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(seriesCursors, StringComparer.OrdinalIgnoreCase);
        var adult = adultOnly is null || adultOnly.Count == 0
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(adultOnly, StringComparer.OrdinalIgnoreCase);
        var family = movies.Where(clip => !adult.Contains(clip.Path)).ToList();
        var late = movies.Where(clip => adult.Contains(clip.Path)).ToList();
        var musicBlock = TimeSpan.FromMinutes(Math.Clamp(musicBlockMinutes, 15, 180));
        var slots = new List<ScheduleSlot>();
        var familyIndex = 0;
        var lateIndex = 0;
        var explicitSlots = seriesSlots is { Count: > 0 };

        for (var day = 0; day < days; day++)
        {
            var dayStart = origin.AddDays(day);
            var dayEnd = dayStart.AddDays(1);
            var musicAt = dayStart.Date.AddHours(musicHour);
            if (musicAt < dayStart)
                musicAt = musicAt.AddDays(1);
            var musicEnd = musicAt + musicBlock;
            if (musicEnd > dayEnd)
                musicEnd = dayEnd;

            var dayBlocks = new List<(DateTime At, List<ScheduleClip> Clips, string Name, int FirstEpisode, int Pass, bool Repeat)>();
            var dailyNewEpisodes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (explicitSlots)
            {
                foreach (var configured in seriesSlots!)
                {
                    var run = FindRun(series, configured);
                    if (run is null)
                        continue;
                    var baseIndex = cursors.GetValueOrDefault(configured.Name);
                    var count = Math.Min(Math.Clamp(configured.EpisodesPerPass, 1, 12), Math.Max(0, run.Episodes.Count - baseIndex));
                    if (count == 0)
                        continue;
                    var dailyEpisodes = run.Episodes.Skip(baseIndex).Take(count).ToList();
                    dailyNewEpisodes[configured.Name] = count;
                    var passes = Math.Clamp(configured.PassesPerDay, 1, 12);
                    var repeatCount = Math.Clamp(configured.RepeatPassesPerDay, 0, Math.Max(0, passes - 1));
                    var firstRepeatPass = passes - repeatCount;
                    var distinctOffset = 0;
                    for (var pass = 0; pass < passes; pass++)
                    {
                        var hour = (configured.Start.TotalHours + pass * 24d / passes) % 24d;
                        var at = dayStart.Date.AddHours(hour);
                        if (at < dayStart)
                            at = at.AddDays(1);
                        var repeat = pass >= firstRepeatPass || configured.RepeatSameDay && pass > 0;
                        var block = repeat ? dailyEpisodes.Take(1).ToList() : dailyEpisodes;
                        var episode = baseIndex + 1 + (repeat ? 0 : Math.Min(distinctOffset, count - 1));
                        if (!repeat)
                            distinctOffset += block.Count;
                        dayBlocks.Add((at, block, configured.Name, episode, pass, repeat));
                    }
                }
            }
            else if (series is { Count: > 0 })
            {
                // Ruta tradicional: cada pase emite los siguientes capítulos y, al terminar la lista,
                // continúa desde el primero (carrusel). El cursor avanza lo emitido en la jornada.
                var daily = new Dictionary<string, List<ScheduleClip>>(StringComparer.OrdinalIgnoreCase);
                var dailyFirst = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var run in series)
                {
                    if (run.Episodes.Count == 0)
                        continue;
                    var count = run.Episodes.Count;
                    var baseIndex = ((cursors.GetValueOrDefault(run.Name) % count) + count) % count;
                    var firstPass = run.Episodes.Skip(baseIndex)
                        .Concat(run.Episodes.Take(baseIndex))
                        .Take(seriesEpisodes)
                        .ToList();
                    daily[run.Name] = firstPass;
                    dailyFirst[run.Name] = baseIndex;
                    dailyNewEpisodes[run.Name] = seriesPasses * seriesEpisodes % count;
                }
                for (var pass = 0; pass < seriesPasses; pass++)
                {
                    var at = dayStart.Date.AddHours(DayStartHour + pass * 24d / seriesPasses);
                    if (at < dayStart)
                        at = at.AddDays(1);
                    foreach (var run in series)
                    {
                        if (!daily.TryGetValue(run.Name, out var firstPass) || firstPass.Count == 0)
                            continue;
                        var count = run.Episodes.Count;
                        var baseIndex = dailyFirst[run.Name];
                        var repeat = seriesRepeatInDay && pass > 0;
                        var block = new List<ScheduleClip>();
                        if (repeat)
                        {
                            block.Add(firstPass[0]);
                        }
                        else
                        {
                            for (var offset = 0; offset < seriesEpisodes; offset++)
                                block.Add(run.Episodes[(baseIndex + pass * seriesEpisodes + offset) % count]);
                        }
                        var firstEpisode = (baseIndex + pass * seriesEpisodes) % count + 1;
                        if (repeat)
                            firstEpisode = baseIndex % count + 1;
                        dayBlocks.Add((at, block, run.Name, firstEpisode, pass, repeat));
                    }
                }
            }

            dayBlocks = dayBlocks.OrderBy(item => item.At).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var blockIndex = 0;
            var cursor = dayStart;
            var daySlotStartIndex = slots.Count;
            var chartIndex = 0;
            var mixNextMusic = false;
            var guard = 0;
            while (cursor < dayEnd && guard++ < 1000)
            {
                if (blockIndex < dayBlocks.Count && cursor >= dayBlocks[blockIndex].At)
                {
                    var pending = dayBlocks[blockIndex++];
                    var episodeOffset = 0;
                    foreach (var clip in pending.Clips)
                    {
                        var length = clip.Seconds > 20 ? clip.Seconds : 90 * 60;
                        slots.Add(new ScheduleSlot(clip.Path, "Serie", cursor, length, "", 0,
                            pending.Name, pending.FirstEpisode + episodeOffset,
                            Path.GetFileNameWithoutExtension(clip.Path) + (pending.Repeat ? " (repetición)" : "")));
                        cursor = cursor.AddSeconds(length);
                        episodeOffset++;
                    }
                    continue;
                }

                if (!mixMusic && music.Count > 0 && cursor >= musicAt && cursor < musicEnd)
                {
                    var clip = music[chartIndex++ % music.Count];
                    var room = (musicEnd - cursor).TotalSeconds;
                    if (room < 40)
                    {
                        cursor = musicEnd;
                        continue;
                    }
                    var known = clip.Seconds > 20;
                    var length = known ? Math.Min(clip.Seconds, room) : Math.Min(210, room);
                    slots.Add(new ScheduleSlot(clip.Path, "Musical", cursor, known ? length : 0, WeekLabel(dayStart)));
                    cursor = cursor.AddSeconds(length);
                    continue;
                }

                var gapEnd = dayEnd;
                if (!mixMusic && music.Count > 0 && cursor < musicAt)
                    gapEnd = musicAt;
                if (blockIndex < dayBlocks.Count && dayBlocks[blockIndex].At > cursor && dayBlocks[blockIndex].At < gapEnd)
                    gapEnd = dayBlocks[blockIndex].At;
                if (blockIndex < dayBlocks.Count && dayBlocks[blockIndex].At > cursor && dayBlocks[blockIndex].At < gapEnd)
                    gapEnd = dayBlocks[blockIndex].At;
                var gap = (gapEnd - cursor).TotalSeconds;
                if (gap <= 0)
                {
                    if (blockIndex < dayBlocks.Count && dayBlocks[blockIndex].At > cursor)
                    {
                        cursor = dayBlocks[blockIndex].At;
                        continue;
                    }
                    break;
                }
                if (mixMusic && music.Count > 0 && (mixNextMusic || movies.Count == 0) && gap >= 40)
                {
                    var clip = music[chartIndex++ % music.Count];
                    var known = clip.Seconds > 20;
                    var length = known ? Math.Min(clip.Seconds, gap) : Math.Min(210, gap);
                    slots.Add(new ScheduleSlot(clip.Path, "Musical", cursor, known ? length : 0, WeekLabel(dayStart)));
                    cursor = cursor.AddSeconds(length);
                    mixNextMusic = movies.Count > 0;
                    continue;
                }
                if (movies.Count == 0 || gap < MinMovieGapSeconds)
                {
                    cursor = gapEnd;
                    continue;
                }

                var isNight = cursor.Hour >= adultStartHour || cursor.Hour < DayStartHour;
                var pool = isNight && late.Count > 0 ? late : family;
                if (pool.Count == 0)
                {
                    cursor = gapEnd;
                    continue;
                }
                var movie = pool[isNight && late.Count > 0 ? lateIndex++ % pool.Count : familyIndex++ % pool.Count];
                var knownMovie = movie.Seconds > 60;
                var fullLength = knownMovie ? movie.Seconds : 90 * 60;
                // La película entra completa; si no cabe antes del próximo programa fijo,
                // se emite desde el inicio y se corta justo al llegar a la hora de la serie.
                var scheduledLength = Math.Min(fullLength, gap);
                slots.Add(new ScheduleSlot(movie.Path, "Película", cursor, knownMovie ? scheduledLength : 0, "", 0, "", 0, "Relleno"));
                cursor = cursor.AddSeconds(scheduledLength);
                mixNextMusic = true;
            }

            foreach (var pair in dailyNewEpisodes)
            {
                var baseIndex = cursors.GetValueOrDefault(pair.Key);
                if (!explicitSlots)
                {
                    var total = series!.FirstOrDefault(run => run.Name.Equals(pair.Key, StringComparison.OrdinalIgnoreCase))?.Episodes.Count ?? 0;
                    cursors[pair.Key] = total > 0 ? (baseIndex + pair.Value) % total : baseIndex;
                    continue;
                }
                var emitted = slots.Skip(daySlotStartIndex)
                    .Where(item => item.Kind == "Serie" && item.SeriesName.Equals(pair.Key, StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.EpisodeNumber)
                    .Where(number => number > baseIndex && number <= baseIndex + pair.Value)
                    .Distinct()
                    .Count();
                cursors[pair.Key] = baseIndex + emitted;
            }
        }

        if (seriesCursors is not null)
        {
            seriesCursors.Clear();
            foreach (var pair in cursors)
                seriesCursors[pair.Key] = pair.Value;
        }
        return slots;
    }

    private static SeriesRun? FindRun(IReadOnlyList<SeriesRun>? runs, SeriesSlot slot)
    {
        if (runs is null)
            return null;
        foreach (var run in runs)
        {
            if (run.Name.Equals(slot.Name, StringComparison.OrdinalIgnoreCase))
                return run;
            if (!string.IsNullOrWhiteSpace(slot.Root) && !string.IsNullOrWhiteSpace(run.Root) &&
                string.Equals(NormalizeRoot(slot.Root), NormalizeRoot(run.Root), StringComparison.OrdinalIgnoreCase))
                return run;
            if (!string.IsNullOrWhiteSpace(slot.Root) && !string.IsNullOrWhiteSpace(run.Root) &&
                string.Equals(Path.GetFileName(NormalizeRoot(slot.Root)), Path.GetFileName(NormalizeRoot(run.Root)), StringComparison.OrdinalIgnoreCase))
                return run;
        }
        return null;
    }

    private static string NormalizeRoot(string root) => root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string Normalize(string text)
    {
        var chars = text.ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : ' ').ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
