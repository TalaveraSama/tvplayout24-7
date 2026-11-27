using System.Globalization;
using System.Xml.Linq;
using Playout.Core;
using Xunit;

namespace Playout.Core.Tests;

public class EpgWriterTests
{
    static string Stamp(DateTime local) =>
        local.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";

    [Fact]
    public void Writes_xmltv_with_utc_times_and_durations()
    {
        var start = new DateTime(2026, 1, 1, 6, 0, 0);
        var items = new List<PlaylistItem>
        {
            new()
            {
                Title = "Película A",
                Subtitle = "2023",
                Gender = "Drama",
                Type = "Película",
                StartsAt = start,
                OutSeconds = 5400
            },
            new()
            {
                Title = "Serie B",
                Type = "Serie",
                StartsAt = start.AddSeconds(5400),
                OutSeconds = 1800
            }
        };
        var path = Path.Combine(Path.GetTempPath(), "epg-test-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            var count = EpgWriter.Write(items, "Canal de prueba", path);
            Assert.Equal(2, count);
            var document = XDocument.Load(path);
            Assert.Equal("tv", document.Root!.Name.LocalName);
            var programmes = document.Root.Elements("programme").ToList();
            Assert.Equal(2, programmes.Count);
            Assert.Equal(Stamp(start), programmes[0].Attribute("start")!.Value);
            Assert.Equal(Stamp(start.AddSeconds(5400)), programmes[0].Attribute("stop")!.Value);
            Assert.Equal("Película A", programmes[0].Element("title")!.Value);
            Assert.Equal("Película", programmes[0].Element("category")!.Value);
            Assert.Equal("Canal de prueba", document.Root.Element("channel")!.Element("display-name")!.Value);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Items_without_start_continue_from_previous_stop()
    {
        var start = new DateTime(2026, 2, 2, 10, 0, 0);
        var items = new List<PlaylistItem>
        {
            new() { Title = "Uno", StartsAt = start, OutSeconds = 600 },
            new() { Title = "Dos", OutSeconds = 600 }
        };
        var path = Path.Combine(Path.GetTempPath(), "epg-test-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            Assert.Equal(2, EpgWriter.Write(items, "", path));
            var programmes = XDocument.Load(path).Root!.Elements("programme").ToList();
            Assert.Equal(Stamp(start.AddSeconds(600)), programmes[1].Attribute("start")!.Value);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
