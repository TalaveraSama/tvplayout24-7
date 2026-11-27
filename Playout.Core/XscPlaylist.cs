using System.Globalization;
using System.Text;

namespace Playout.Core;

/// <summary>
/// Lector/escritor del formato de lista nativo de XTV Suite (.xsc), el que usa XPlayout.
/// Formato INI: [GENERAL] + una sección [CLIPn] por elemento.
/// Duraciones escalares en centésimas de segundo; MarkIn/MarkOut en segundos.
/// </summary>
public sealed record XscClip(
    string Title,
    string Path,
    double MarkIn,
    double MarkOut,
    string Gender,
    string Type,
    DateTime? StartsAt,
    bool IsLive)
{
    public double Duration => MarkOut > MarkIn ? MarkOut - MarkIn : 0;
}

public static class XscPlaylist
{
    public static IReadOnlyList<XscClip> Read(string file)
    {
        if (!File.Exists(file))
            throw new FileNotFoundException("No existe la lista .xsc.", file);
        var text = File.ReadAllText(file, Encoding.UTF8);
        if (text.Contains('\uFFFD'))
            text = File.ReadAllText(file, Encoding.Latin1);
        return Parse(text);
    }

    public static IReadOnlyList<XscClip> Parse(string text)
    {
        var clips = new List<(int Number, Dictionary<string, string> Values)>();
        Dictionary<string, string>? current = null;
        var currentNumber = int.MaxValue;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
                continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var section = line[1..^1].Trim();
                if (section.Equals("GENERAL", StringComparison.OrdinalIgnoreCase))
                {
                    current = null;
                    continue;
                }
                if (section.StartsWith("CLIP", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(section[4..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                {
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    clips.Add((number, current));
                    currentNumber = number;
                }
                else
                {
                    current = null;
                }
                continue;
            }
            if (current is null)
                continue;
            var separator = line.IndexOf('=');
            if (separator <= 0)
                continue;
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            current[key] = value;
        }

        var result = new List<XscClip>(clips.Count);
        foreach (var (_, values) in clips.OrderBy(item => item.Number))
        {
            var title = Get(values, "Title");
            var source = Get(values, "Source");
            var url = Get(values, "URL");
            var media = Get(values, "MediaName");
            var isLive = source.Equals("LINE", StringComparison.OrdinalIgnoreCase) && url.Length > 0;
            var path = isLive ? url : media;
            if (path.Length == 0)
                continue;
            var markIn = Seconds(Get(values, "MarkIn"), 0);
            var markOut = Seconds(Get(values, "MarkOut"), 0);
            if (markOut <= markIn)
            {
                var centiseconds = Seconds(Get(values, "Duration"), 0);
                markOut = markIn + centiseconds / 100d;
            }
            result.Add(new XscClip(
                title.Length == 0 ? Path.GetFileNameWithoutExtension(path) : title,
                path,
                Math.Max(0, markIn),
                Math.Max(0, markOut),
                Get(values, "Gender"),
                Get(values, "Type"),
                Date(Get(values, "StartTime")),
                isLive));
        }
        return result;
    }

    public static string Serialize(IEnumerable<XscClip> clips)
    {
        var list = clips.ToList();
        var builder = new StringBuilder();
        builder.Append("[GENERAL]\r\n");
        builder.Append("ClipNumber=").Append(list.Count == 0 ? 1 : list.Count).Append("\r\n");
        for (var index = 0; index < list.Count; index++)
        {
            var clip = list[index];
            builder.Append("[CLIP").Append(index + 1).Append("]\r\n");
            builder.Append("Title=").Append(clip.Title).Append("\r\n");
            builder.Append("Source=").Append(clip.IsLive ? "LINE" : "FILE").Append("\r\n");
            builder.Append("MediaName=").Append(clip.IsLive ? "" : clip.Path).Append("\r\n");
            builder.Append("URL=").Append(clip.IsLive ? clip.Path : "").Append("\r\n");
            builder.Append("Duration=").Append(Math.Round(clip.Duration * 100, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            builder.Append("MarkIn=").Append(clip.MarkIn.ToString("0.###", CultureInfo.InvariantCulture)).Append("\r\n");
            builder.Append("MarkOut=").Append(clip.MarkOut.ToString("0.###", CultureInfo.InvariantCulture)).Append("\r\n");
            builder.Append("Gender=").Append(clip.Gender).Append("\r\n");
            builder.Append("Type=").Append(clip.Type).Append("\r\n");
            if (clip.StartsAt is DateTime start)
                builder.Append("StartTime=").Append(start.ToString("dd-MM-yyyy HH:mm:ss.ff", CultureInfo.InvariantCulture)).Append("\r\n");
            builder.Append("\r\n");
        }
        return builder.ToString();
    }

    public static void Write(string file, IEnumerable<XscClip> clips) =>
        File.WriteAllText(file, Serialize(clips), new UTF8Encoding(false));

    static string Get(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value.Trim() : "";

    static double Seconds(string value, double fallback) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;

    static DateTime? Date(string value) =>
        DateTime.TryParseExact(value, ["dd-MM-yyyy HH:mm:ss.ff", "dd-MM-yyyy HH:mm:ss", "dd-MM-yyyy H:mm:ss.ff"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : null;
}
