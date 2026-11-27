using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Playout.Core;

/// <summary>
/// ProgramaciÃ³n profesional: horarios fijos + relleno automÃ¡tico (musicales, cortes).
/// Cada dÃ­a tiene una lista de anclas (fixed slots). Entre anclas se rellena con pelÃ­culas/musicales/cortes.
/// </summary>
public sealed record FixedSlot(
    string Name,
    string Kind,              // "Serie" | "PelÃ­cula" | "Live" | "Corte" | "Musical"
    TimeSpan Start,           // hora exacta en el dÃ­a (0-24h)
    int? DurationSeconds,     // null = duraciÃ³n real del clip; >0 = forzar duraciÃ³n
    string? RootPath,         // para series: carpeta raÃ­z
    int PassesPerDay = 1,     // repeticiones en el dÃ­a (reemisiÃ³n)
    int EpisodesPerPass = 1,  // episodios por pase
    bool IsFixed = true       // si false, es relleno
);

public sealed record ScheduledItem(
    string Path,
    string Title,
    string Kind,
    DateTime StartsAt,
    DateTime EndsAt,
    double DurationSeconds,
    string SourceKind,        // "Fixed" | "FillerMovie" | "FillerMusic" | "FillerCommercial"
    int EpisodeIndex = -1     // para series
);

public static class ProfessionalScheduler
{
    public const int DayStartHour = 6;
    private const int MinFillerGap = 30; // segundos mÃ­nimos para insertar relleno

    /// <summary>
    /// Construye la programaciÃ³n para N dÃ­as.
    /// </summary>
    public static IReadOnlyList<ScheduledItem> Build(
        IReadOnlyList<ScheduleClip> movies,
        IReadOnlyList<ScheduleClip> music,
        IReadOnlyList<ScheduleClip> commercials,
        IReadOnlyList<SeriesRun> seriesRuns,
        IReadOnlyList<FixedSlot> fixedSlots,
        DateTime origin,           // primer dÃ­a a las 06:00
        int days,
        IDictionary<string, int>? seriesCursors = null,
        bool mixMusic = false,
        int musicBlockMinutes = 60,
        int musicHour = 20,
        IReadOnlyCollection<string>? adultOnly = null,
        int adultStartHour = 22)
    {
        var cursor = seriesCursors ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var adult = adultOnly is null || adultOnly.Count == 0
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(adultOnly, StringComparer.OrdinalIgnoreCase);
        var familyMovies = movies.Where(c => !adult.Contains(c.Path)).ToList();
        var lateMovies = movies.Where(c => adult.Contains(c.Path)).ToList();
        var musicList = music.ToList();
        var commercialList = commercials.ToList();
        var rnd = new Random();

        // Indexar series por nombre
        var seriesByName = seriesRuns.ToDictionary(r => r.Name, r => r, StringComparer.OrdinalIgnoreCase);

        var result = new List<ScheduledItem>();

        for (int day = 0; day < days; day++)
        {
            var dayStart = origin.AddDays(day);
            var dayEnd = dayStart.AddDays(1);
            var anchorLimit = dayStart.AddHours(36);
            var musicAt = dayStart.Date.AddHours(musicHour);
            if (musicAt < dayStart) musicAt = musicAt.AddDays(1);
            var musicEnd = musicAt + TimeSpan.FromMinutes(musicBlockMinutes);
            if (musicEnd > dayEnd) musicEnd = dayEnd;

            // Expandir fixed slots del dÃ­a (incluyendo repeticiones PassesPerDay)
            var dayAnchors = new List<(DateTime At, FixedSlot Slot, int PassIndex, List<ScheduleClip> Episodes)>();
            foreach (var slot in fixedSlots.Where(s => s.IsFixed))
            {
                var passes = Math.Clamp(slot.PassesPerDay, 1, 12);
                var episodesPerPass = Math.Clamp(slot.EpisodesPerPass, 1, 12);

                // Para series: pre-calcular episodios del dÃ­a (cursor avanza 1 por dÃ­a)
                List<ScheduleClip> dayEpisodes = new();
                if (slot.Kind == "Serie" && seriesByName.TryGetValue(slot.Name, out var run) && run.Episodes.Count > 0)
                {
                    var baseIdx = cursor.TryGetValue(slot.Name, out var cur) ? cur : 0;
                    for (int ep = 0; ep < episodesPerPass; ep++)
                    {
                        var idx = baseIdx + ep;
                        if (idx >= run.Episodes.Count) break;
                        dayEpisodes.Add(run.Episodes[idx]);
                    }
                    if (dayEpisodes.Count > 0)
                        cursor[slot.Name] = baseIdx + dayEpisodes.Count;
                }

                for (int pass = 0; pass < passes; pass++)
                {
                    var hours = slot.Start.TotalHours + pass * 24.0 / passes;
                    var at = dayStart.Date.AddHours(hours);
                    while (at < dayStart) at = at.AddDays(1);
                    while (at >= anchorLimit) at = at.AddDays(-1);
                    if (at < dayStart || at >= anchorLimit) continue;
                    dayAnchors.Add((at, slot, pass, dayEpisodes));
                }
            }

            // Ordenar anclas por hora
            dayAnchors.Sort((a, b) => a.At.CompareTo(b.At));

            // Cursor recorre el dÃ­a
            var cursorTime = dayStart;
            var musicIdx = 0;
            var commercialIdx = 0;
            var familyIdx = 0;
            var lateIdx = 0;
            var fillCount = 0;

            foreach (var anchor in dayAnchors)
            {
                var gapEnd = anchor.At;
                var gap = (gapEnd - cursorTime).TotalSeconds;

                // Rellenar hueco antes de la ancla
                if (gap >= MinFillerGap)
                {
                    cursorTime = FillGap(cursorTime, gapEnd, gap, ref cursorTime, ref musicIdx, ref commercialIdx, ref familyIdx, ref lateIdx, ref fillCount,
                        familyMovies, lateMovies, musicList, commercialList, musicAt, musicEnd, mixMusic, adultStartHour, rnd, result);
                }

                // Emitir la ancla (programa fijo)
                cursorTime = EmitFixed(anchor, anchorLimit, result);
            }

            // Rellenar resto del dÃ­a hasta dayEnd
            var finalGap = (anchorLimit - cursorTime).TotalSeconds;
            if (finalGap >= MinFillerGap)
            {
                FillGap(cursorTime, anchorLimit, finalGap, ref cursorTime, ref musicIdx, ref commercialIdx, ref familyIdx, ref lateIdx, ref fillCount,
                    familyMovies, lateMovies, musicList, commercialList, musicAt, musicEnd, mixMusic, adultStartHour, rnd, result);
            }
        }

        return result;
    }

    static DateTime FillGap(DateTime from, DateTime to, double gapSeconds,
        ref DateTime cursor, ref int musicIdx, ref int commercialIdx,
        ref int familyIdx, ref int lateIdx, ref int fillCount,
        IReadOnlyList<ScheduleClip> familyMovies,
        IReadOnlyList<ScheduleClip> lateMovies,
        IReadOnlyList<ScheduleClip> musicList,
        IReadOnlyList<ScheduleClip> commercialList,
        DateTime musicAt, DateTime musicEnd,
        bool mixMusic, int adultStartHour,
        Random rnd, List<ScheduledItem> result)
    {
        var end = from;
        while (end < to)
        {
            var remaining = (to - end).TotalSeconds;
            bool isMusicWindow = !mixMusic && musicList.Count > 0 && end >= musicAt && end < musicEnd;
            bool isNight = end.Hour >= adultStartHour || end.Hour < DayStartHour;

            // Prioridad: corte comercial > musical (en ventana) > pelÃ­cula > musical (mix)
            ScheduleClip? clip = null;
            string sourceKind = "FillerMovie";

            if (commercialList.Count > 0 && fillCount++ % 4 == 0) // un corte cada 4 rellenos
            {
                clip = commercialList[commercialIdx % commercialList.Count];
                commercialIdx++;
                sourceKind = "FillerCommercial";
            }
            else if (isMusicWindow)
            {
                clip = musicList[musicIdx % musicList.Count];
                musicIdx++;
                sourceKind = "FillerMusic";
            }
            else if (mixMusic && musicList.Count > 0 && rnd.NextDouble() < 0.3)
            {
                clip = musicList[musicIdx % musicList.Count];
                musicIdx++;
                sourceKind = "FillerMusic";
            }
            else
            {
                if (isNight && lateMovies.Count > 0)
                {
                    clip = lateMovies[lateIdx % lateMovies.Count];
                    lateIdx++;
                }
                else if (familyMovies.Count > 0)
                {
                    clip = familyMovies[familyIdx % familyMovies.Count];
                    familyIdx++;
                }
                else if (musicList.Count > 0)
                {
                    clip = musicList[musicIdx % musicList.Count];
                    musicIdx++;
                    sourceKind = "FillerMusic";
                }
                else
                {
                    break; // nada que emitir
                }
            }

            if (clip == null) break;

            var dur = clip.Seconds > 20 ? clip.Seconds : (sourceKind == "FillerMusic" ? 180 : 300);
            if (dur > remaining) dur = remaining;
            if (dur < 10) break;

            result.Add(new ScheduledItem(
                clip.Path, Path.GetFileNameWithoutExtension(clip.Path), sourceKind,
                end, end.AddSeconds(dur), dur, sourceKind));

            end = end.AddSeconds(dur);
        }
        return end;
    }

    static DateTime EmitFixed((DateTime At, FixedSlot Slot, int PassIndex, List<ScheduleClip> Episodes) anchor, DateTime dayEnd, List<ScheduledItem> result)
    {
        var (at, slot, passIdx, episodes) = anchor;
        if (at >= dayEnd) return at;

        if (slot.Kind == "Serie" && episodes.Count > 0)
        {
            foreach (var ep in episodes)
            {
                var dur = ep.Seconds > 20 ? ep.Seconds : 90 * 60;
                if (slot.DurationSeconds.HasValue) dur = slot.DurationSeconds.Value;
                result.Add(new ScheduledItem(ep.Path, Path.GetFileNameWithoutExtension(ep.Path), "Serie",
                    at, at.AddSeconds(dur), dur, "Fixed", 0));
                at = at.AddSeconds(dur);
            }
            return at;
        }
        else if (slot.Kind == "Corte" && slot.DurationSeconds.HasValue)
        {
            // Corte comercial de duraciÃ³n fija (sin clip especÃ­fico)
            var dur = slot.DurationSeconds.Value;
            result.Add(new ScheduledItem("", slot.Name, "Corte", at, at.AddSeconds(dur), dur, "Fixed"));
            return at.AddSeconds(dur);
        }
        else
        {
            // PelÃ­cula, Live, Musical fijo - se resuelve en runtime con clip real
            var dur = slot.DurationSeconds ?? 90 * 60;
            result.Add(new ScheduledItem("", slot.Name, slot.Kind, at, at.AddSeconds(dur), dur, "Fixed"));
            return at.AddSeconds(dur);
        }
    }
}

