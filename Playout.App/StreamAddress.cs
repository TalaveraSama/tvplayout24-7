namespace Playout;

public static class StreamAddress
{
    public static readonly string[] Platforms = ["YouTube", "Twitch", "Facebook", "vMix", "OBS", "SRT", "Otra"];

    public static string DefaultServer(string platform) => platform switch
    {
        "YouTube" => "rtmp://a.rtmp.youtube.com/live2",
        "Twitch" => "rtmp://live.twitch.tv/app",
        "Facebook" => "rtmps://live-api-s.facebook.com:443/rtmp",
        "vMix" => "rtmp://127.0.0.1:1935/live",
        "OBS" => "udp://127.0.0.1:9999",
        "SRT" => "srt://0.0.0.0:9000?mode=caller",
        _ => ""
    };

    public static string? Build(StreamDestination destination)
    {
        var platform = destination.Platform ?? "";
        var server = (destination.Server ?? "").Trim().TrimEnd('/');
        var key = (destination.Key ?? "").Trim().Trim('/');
        if (key.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase) || key.StartsWith("rtmps://", StringComparison.OrdinalIgnoreCase) || key.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) || key.StartsWith("srt://", StringComparison.OrdinalIgnoreCase))
            return key;
        if (server.Length == 0)
            server = DefaultServer(platform);
        if (server.StartsWith("srt://", StringComparison.OrdinalIgnoreCase))
        {
            if (key.Length == 0)
                return server;
            var separator = server.Contains('?') ? "&" : "?";
            return server + separator + "streamid=" + Uri.EscapeDataString(key);
        }
        if (platform == "OBS" || server.StartsWith("udp://", StringComparison.OrdinalIgnoreCase))
        {
            if (server.Length == 0)
                return null;
            return server.Contains("pkt_size=", StringComparison.OrdinalIgnoreCase) ? server : server + "?pkt_size=1316";
        }
        if (server.Length == 0)
            return null;
        if (key.Length == 0)
            return platform is "YouTube" or "Twitch" or "Facebook" ? null : server;
        return server + "/" + key;
    }
}
