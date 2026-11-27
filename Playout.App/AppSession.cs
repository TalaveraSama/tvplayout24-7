using System.IO;
using System.Text.Json;
using Playout.Core;

namespace Playout;

public sealed class AppSession
{
    public string? PlaylistPath { get; set; }
    public bool Loop { get; set; } = true;
    public bool Cg { get; set; }
    public bool TitleAuto { get; set; } = true;
    public bool Mode247 { get; set; }
    public string TitleTemplate { get; set; } = "Barra";
    public int TitleScale { get; set; } = 60;
    public string TitleBack { get; set; } = "#101828";
    public string TitleInk { get; set; } = "#F4F7FB";
    public string TitleAccent { get; set; } = "#E53935";
    public int TitleOpacity { get; set; } = 90;
    public double LogoX { get; set; } = 0.84;
    public double LogoY { get; set; } = 0.03;
    public double LogoW { get; set; } = 0.13;
    public double LogoH { get; set; } = 0.18;
    public double BarX { get; set; } = 0.02;
    public double BarY { get; set; } = 0.72;
    public double BarW { get; set; } = 0.78;
    public double BarH { get; set; } = 0.22;
    public int TitleEverySeconds { get; set; } = 180;
    public int TitleHoldSeconds { get; set; } = 12;
    public double Volume { get; set; } = 1;
    public int Monitor { get; set; }
    public string? LogoPath { get; set; }
    public string? TmdbApiKey { get; set; }
    public int StreamVideoKbps { get; set; } = 4500;
    public string StreamProfile { get; set; } = "HD";
    public List<StreamDestination> Destinations { get; set; } = [];
    public AdBreakPlan Breaks { get; set; } = new();
    public string? LastBreakSlot { get; set; }
    public string? MovieFolder { get; set; }
    public string? MusicFolder { get; set; }
    public int ScheduleDays { get; set; } = 7;
    public int? MusicHour { get; set; } = 20;
    public int MusicBlockMinutes { get; set; } = 60;
    public string? SeriesFolder { get; set; }
    public string? YtSeriesFolder { get; set; }
    public bool SeriesOn { get; set; }
    public int SeriesPasses { get; set; } = 3;
    public int SeriesEpisodes { get; set; } = 3;
    public bool SeriesRepeatInDay { get; set; }
    public bool MixMusic { get; set; }
    public Dictionary<string, int> SeriesCursors { get; set; } = [];
    public List<SeriesSlot> SeriesSlots { get; set; } = [];
    public int SeriesPassesPerDay { get; set; } = 2;
    public int SeriesEpisodesPerPass { get; set; } = 1;
    public int SeriesRepeatPassesPerDay { get; set; } = 1;
    public bool RepeatSeriesEpisodeSameDay { get; set; }
    public int StreamAudioDelayFrames { get; set; }
    public List<LiveEvent> LiveEvents { get; set; } = [];
    public string? TitleTemplatePath { get; set; }
    public string? TitleTemplateKind { get; set; }
    public Dictionary<string, Dictionary<string, string>> TitleFieldMaps { get; set; } = [];
    public bool AdultNightOnly { get; set; } = true;
    public int AdultHour { get; set; } = 22;

    public static AppSession Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new AppSession();
            return JsonSerializer.Deserialize<AppSession>(File.ReadAllText(path)) ?? new AppSession();
        }
        catch (IOException)
        {
            return new AppSession();
        }
        catch (JsonException)
        {
            return new AppSession();
        }
    }

    public void Save(string path)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
