using System.Globalization;
using System.Xml.Linq;

namespace Playout.Core;

public static class EpgWriter
{
    public const string ChannelId = "playout";

    public static int Write(IEnumerable<PlaylistItem> items, string channelName, string path)
    {
        var channel = string.IsNullOrWhiteSpace(channelName) ? "Playout" : channelName.Trim();
        var programmes = new List<XElement>();
        DateTime? cursor = null;
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Title))
                continue;
            var start = item.StartsAt ?? cursor;
            if (start is null)
                continue;
            var seconds = item.OutSeconds - item.InSeconds;
            if (seconds <= 0)
                seconds = 90 * 60;
            var stop = start.Value.AddSeconds(seconds);
            cursor = stop;
            var programme = new XElement("programme",
                new XAttribute("start", Stamp(start.Value)),
                new XAttribute("stop", Stamp(stop)),
                new XAttribute("channel", ChannelId),
                new XElement("title", new XAttribute("lang", "es"), item.Title));
            var description = string.Join(" · ", new[] { item.Subtitle, item.Gender }.Where(text => !string.IsNullOrWhiteSpace(text)));
            if (description.Length > 0)
                programme.Add(new XElement("desc", new XAttribute("lang", "es"), description));
            if (!string.IsNullOrWhiteSpace(item.Type))
                programme.Add(new XElement("category", new XAttribute("lang", "es"), item.Type));
            programmes.Add(programme);
        }

        var document = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XDocumentType("tv", null, "xmltv.dtd", null),
            new XElement("tv",
                new XAttribute("generator-info-name", "Playout"),
                new XElement("channel",
                    new XAttribute("id", ChannelId),
                    new XElement("display-name", channel)),
                programmes));
        document.Save(path);
        return programmes.Count;
    }

    static string Stamp(DateTime local) =>
        local.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";
}
