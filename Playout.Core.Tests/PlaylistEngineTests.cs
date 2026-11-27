using Playout.Core;
using Xunit;

namespace Playout.Core.Tests;

public class TimecodeTests
{
    [Fact]
    public void Format_uses_frames()
    {
        Assert.Equal("00:00:01:12", Timecode.Format(1.5, 25));
    }

    [Theory]
    [InlineData("00:00:10:00", 10)]
    [InlineData("90.5", 90.5)]
    [InlineData("1:02", 62)]
    public void Parse_accepts_clock_and_seconds(string text, double expected)
    {
        Assert.True(Timecode.TryParse(text, 25, out var seconds));
        Assert.Equal(expected, seconds, 3);
    }
}

public class PlaylistEngineTests
{
    [Fact]
    public void Take_airs_preview_and_prepares_the_next_ready_item()
    {
        var engine = Sample();
        var cue = engine.Prepare(0);
        Assert.Equal(0, cue!.Index);

        var aired = engine.Take();
        Assert.Equal(0, aired!.Index);
        Assert.Equal(ItemStatus.OnAir, engine.Document.Items[0].Status);
        Assert.Equal(1, engine.PreviewIndex);
        Assert.Equal(ItemStatus.Preparing, engine.Document.Items[1].Status);
    }

    [Fact]
    public void Reaching_the_out_point_with_automation_marks_the_clip_aired()
    {
        var engine = Sample();
        engine.Prepare(0);
        engine.Take();
        Assert.Equal(ClockAction.None, engine.OnProgramClock(2));
        Assert.Equal(ClockAction.Advance, engine.OnProgramClock(5));

        var next = engine.Take(finished: true);
        Assert.Equal(1, next!.Index);
        Assert.Equal(ItemStatus.Aired, engine.Document.Items[0].Status);
        Assert.Equal(ItemStatus.OnAir, engine.Document.Items[1].Status);
    }

    [Fact]
    public void Early_take_marks_the_current_clip_interrupted()
    {
        var engine = Sample();
        engine.Prepare(0);
        engine.Take();
        engine.Prepare(1);
        engine.Take();
        Assert.Equal(ItemStatus.Interrupted, engine.Document.Items[0].Status);
        Assert.Equal(ItemStatus.OnAir, engine.Document.Items[1].Status);
    }

    [Fact]
    public void Hold_when_automation_is_off()
    {
        var engine = Sample();
        engine.Automation = false;
        engine.Prepare(0);
        engine.Take();
        Assert.Equal(ClockAction.Hold, engine.OnProgramClock(5));
        Assert.Equal(ItemStatus.OnAir, engine.Document.Items[0].Status);
    }

    [Fact]
    public void Move_keeps_the_on_air_row_attached_to_the_same_item()
    {
        var engine = Sample();
        engine.Prepare(0);
        engine.Take();
        var id = engine.Document.Items[0].Id;
        engine.Move(0, 2);
        Assert.Equal(2, engine.OnAirIndex);
        Assert.Equal(id, engine.Document.Items[2].Id);
    }

    [Fact]
    public void Round_trip_resets_live_statuses()
    {
        var path = Path.Combine(Path.GetTempPath(), "playout-test-" + Guid.NewGuid().ToString("N") + ".playlist.json");
        try
        {
            var engine = Sample();
            engine.Prepare(0);
            engine.Take();
            engine.Document.Save(path);
            var loaded = PlaylistDocument.Load(path);
            Assert.Equal(ItemStatus.Ready, loaded.Items[0].Status);
            Assert.Equal("Nota", loaded.Items[0].Title);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Loop_comes_back_to_the_first_item()
    {
        var engine = Sample();
        engine.Loop = true;
        engine.Prepare(0);
        engine.Take();
        engine.Take(finished: true);
        var last = engine.Take(finished: true);
        Assert.Equal(2, last!.Index);
        Assert.Equal(0, engine.PreviewIndex);
        var back = engine.Take(finished: true);
        Assert.Equal(0, back!.Index);
        Assert.Equal(ItemStatus.OnAir, engine.Document.Items[0].Status);
    }

    [Fact]
    public void Unchecked_item_is_not_the_automatic_next()
    {
        var engine = Sample();
        engine.Document.Items[1].Checked = false;
        engine.Prepare(0);
        engine.Take();
        Assert.Equal(2, engine.PreviewIndex);
    }

    [Fact]
    public void File_duration_ends_a_clip_whose_out_point_was_not_saved()
    {
        var engine = Sample();
        engine.Document.Items[0].OutSeconds = 0;
        engine.Prepare(0);
        engine.Take();
        Assert.Equal(ClockAction.Advance, engine.OnProgramClock(10, knownDuration: 10));
    }

    [Fact]
    public void File_name_keeps_a_title_that_is_only_a_number()
    {
        var (title, year) = MovieTitle.FromFileName(@"Z:\peliculas\1917.mkv");
        Assert.Equal("1917", title);
        Assert.Null(year);
    }

    [Fact]
    public void File_name_drops_resolution_and_reads_the_year()
    {
        var (title, year) = MovieTitle.FromFileName(@"Z:\peliculas\Sister Death (2023) [1080p].mkv");
        Assert.Equal("Sister Death", title);
        Assert.Equal(2023, year);
    }

    [Fact]
    public void On_screen_title_drops_the_year_and_keeps_a_numbered_name()
    {
        Assert.Equal("Sister Death", MovieTitle.OnScreen("Sister Death (2023) [1080p]"));
        Assert.Equal("Hermana muerte", MovieTitle.OnScreen("Hermana muerte (2023)"));
        Assert.Equal("1917", MovieTitle.OnScreen("1917"));
    }

    [Fact]
    public void Spanish_audio_does_not_ask_for_subtitles()
    {
        var plan = LanguagePlanner.Choose(
        [
            new MediaStreamInfo(1, "audio", "es", "Español"),
            new MediaStreamInfo(2, "audio", "en", "English"),
            new MediaStreamInfo(3, "subtitle", "es", "Español")
        ]);
        Assert.Equal(1, plan.AudioTrackId);
        Assert.Null(plan.SubtitleTrackId);
        Assert.False(plan.UseExternalSubtitle);
    }

    [Fact]
    public void English_audio_uses_spanish_subtitles()
    {
        var plan = LanguagePlanner.Choose(
        [
            new MediaStreamInfo(4, "audio", "en", "English"),
            new MediaStreamInfo(5, "audio", "fr", "Français"),
            new MediaStreamInfo(8, "subtitle", "en", "English"),
            new MediaStreamInfo(9, "subtitle", "es-MX", "Latino")
        ]);
        Assert.Equal(4, plan.AudioTrackId);
        Assert.Equal(9, plan.SubtitleTrackId);
        Assert.False(plan.UseExternalSubtitle);
    }

    [Fact]
    public void English_audio_without_embedded_subtitles_asks_for_a_file()
    {
        var plan = LanguagePlanner.Choose([new MediaStreamInfo(4, "audio", "eng", "English 5.1")]);
        Assert.Equal(4, plan.AudioTrackId);
        Assert.True(plan.UseExternalSubtitle);
    }

    private static PlaylistEngine Sample()
    {
        var engine = new PlaylistEngine();
        engine.Add(Item("Nota", 0, 5));
        engine.Add(Item("Bloque", 0, 8));
        engine.Add(Item("Cierre", 1, 4));
        return engine;
    }

    [Fact]
    public void Movie_link_keeps_the_tmdb_id()
    {
        var parsed = TmdbQuery.Parse("https://www.themoviedb.org/movie/955531-hermana-muerte");
        Assert.Equal(955531, parsed.MovieId);
    }

    [Fact]
    public void Plain_title_stays_search_text()
    {
        var parsed = TmdbQuery.Parse("Hermana muerte");
        Assert.Null(parsed.MovieId);
        Assert.Equal("Hermana muerte", parsed.Text);
    }

    [Fact]
    public void Clock_break_fires_once_inside_its_minute()
    {
        var at = new DateTime(2026, 11, 14, 18, 30, 10);
        var key = AdBreakPlanner.DueSlot(at, ["18:30", "21:00"], null);
        Assert.Equal("2026-11-14 18:30", key);
        Assert.Null(AdBreakPlanner.DueSlot(at, ["18:30"], key));
        Assert.Null(AdBreakPlanner.DueSlot(at.AddMinutes(2), ["18:30"], null));
    }

    [Fact]
    public void Random_pod_respects_the_count_and_does_not_repeat()
    {
        var pool = new List<AdSpot>
        {
            new() { Title = "A", Path = "a.mp4", Seconds = 20 },
            new() { Title = "B", Path = "b.mp4", Seconds = 20 },
            new() { Title = "C", Path = "c.mp4", Seconds = 20 },
            new() { Title = "D", Path = "d.mp4", Seconds = 20 }
        };
        var pod = AdBreakPlanner.BuildPod(pool, 3, 90, new Random(1), []);
        Assert.Equal(3, pod.Count);
        Assert.Equal(3, pod.Select(spot => spot.Path).Distinct().Count());
    }

    [Fact]
    public void Pod_stops_when_the_next_spot_would_pass_the_limit()
    {
        var pool = new List<AdSpot>
        {
            new() { Title = "Largo", Path = "largo.mp4", Seconds = 40 },
            new() { Title = "Otro", Path = "otro.mp4", Seconds = 40 }
        };
        var pod = AdBreakPlanner.BuildPod(pool, 4, 50, new Random(2), []);
        Assert.Single(pod);
    }

    [Fact]
    public void Quiet_audio_comes_up_and_hot_audio_stays_under_the_ceiling()
    {
        var leveler = new AudioLeveler();
        var quiet = Tone(1200);
        leveler.Process(quiet);
        Assert.True(Peak(quiet) > 1200);

        var hot = Tone(32000);
        for (var pass = 0; pass < 8; pass++)
            leveler.Process(hot);
        Assert.InRange(Peak(hot), 1, 28000);
    }

    private static byte[] Tone(short amplitude)
    {
        var pcm = new byte[4800];
        for (var i = 0; i < pcm.Length; i += 2)
        {
            var sample = (i / 2 % 2 == 0) ? amplitude : (short)-amplitude;
            pcm[i] = (byte)(sample & 0xFF);
            pcm[i + 1] = (byte)((sample >> 8) & 0xFF);
        }
        return pcm;
    }

    private static int Peak(byte[] pcm)
    {
        var peak = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = (short)(pcm[i] | (pcm[i + 1] << 8));
            peak = Math.Max(peak, Math.Abs(sample));
        }
        return peak;
    }

    [Fact]
    public void Seven_day_loop_repeats_the_movie_and_the_weekly_chart()
    {
        var origin = new DateTime(2026, 11, 16, 6, 0, 0);
        var movies = new[] { new ScheduleClip("pelis\\hermana.mkv", 2 * 3600) };
        var music = new[] { new ScheduleClip("hits\\tema.mp4", 180) };
        var slots = DayLoopPlanner.Build(movies, music, origin, 7, 20, 60);
        Assert.Equal(7, slots.Where(slot => slot.Kind == "Musical").Select(slot => slot.Starts.Date).Distinct().Count());
        Assert.Contains(slots, slot => slot.Kind == "Película" && slot.OutSeconds == 2 * 3600);
        Assert.Equal(20, slots.Count(slot => slot.Kind == "Musical" && slot.Starts.Date == origin.Date));
        Assert.StartsWith("Lo más pegado", slots.First(slot => slot.Kind == "Musical").Line);
    }

    [Fact]
    public void Chart_puts_the_matching_clip_first()
    {
        var music = new[]
        {
            new ScheduleClip("hits\\otra cosa.mp4", 200),
            new ScheduleClip("hits\\Bad Bunny - DtMF.mp4", 200)
        };
        var ordered = DayLoopPlanner.OrderByChart(music, ["DtMF", "Otra"]);
        Assert.EndsWith("DtMF.mp4", ordered[0].Path);
    }

    [Theory]
    [InlineData(0, 7)]
    [InlineData(15, 15)]
    [InlineData(30, 30)]
    [InlineData(99, 7)]
    public void Horizon_is_seven_fifteen_or_thirty(int asked, int expected)
    {
        Assert.Equal(expected, DayLoopPlanner.ClampDays(asked));
    }

    private static PlaylistItem Item(string title, double start, double end) => new()
    {
        Title = title,
        MediaPath = title + ".mp4",
        InSeconds = start,
        OutSeconds = end
    };
}
