namespace Playout;

public sealed record StreamProfile(string Key, string Label, int Width, int Height, int Kbps)
{
    public override string ToString() => Label;
}

public static class StreamProfiles
{
    public static readonly StreamProfile[] All =
    [
        new("SD", "SD 480p · 1.5 Mb/s", 854, 480, 1500),
        new("HD25", "HD 720p · 2.5 Mb/s", 1280, 720, 2500),
        new("HD", "HD 720p · 4.5 Mb/s", 1280, 720, 4500),
        new("HD6", "HD 720p · 6 Mb/s", 1280, 720, 6000),
        new("FHD25", "FHD 1080p · 2.5 Mb/s", 1920, 1080, 2500),
        new("FHD", "FHD 1080p · 6 Mb/s", 1920, 1080, 6000),
        new("FHD8", "FHD 1080p · 8 Mb/s", 1920, 1080, 8000),
        new("4K", "4K 2160p · 20 Mb/s", 3840, 2160, 20000)
    ];

    public static StreamProfile Default => Find("HD") ?? All[0];

    public static StreamProfile? Find(string? key) =>
        All.FirstOrDefault(profile => string.Equals(profile.Key, key, StringComparison.OrdinalIgnoreCase));

    public static StreamProfile Nearest(int kbps) =>
        All.OrderBy(profile => Math.Abs(profile.Kbps - kbps)).ThenBy(profile => profile.Width).First();

    public static StreamProfile Recommended(string? platform) => platform switch
    {
        "YouTube" => Find("FHD")!,
        "Facebook" => Find("FHD")!,
        "Twitch" => Find("HD")!,
        "vMix" => Find("HD")!,
        "OBS" => Find("HD")!,
        _ => Default
    };

    public static bool TryResolve(string? key, out int width, out int height, out int kbps)
    {
        var profile = Find(key) ?? Default;
        width = profile.Width;
        height = profile.Height;
        kbps = profile.Kbps;
        return true;
    }
}
