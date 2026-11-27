using System.Text.Json;
using System.Text.Json.Serialization;

namespace Playout.Core;

public sealed class PlaylistDocument
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "Lista";
    public double FramesPerSecond { get; set; } = 25;
    public List<PlaylistItem> Items { get; set; } = [];

    public static PlaylistDocument Load(string path)
    {
        var json = File.ReadAllText(path);
        var doc = JsonSerializer.Deserialize<PlaylistDocument>(json, JsonOptions())
            ?? throw new InvalidDataException("La lista está vacía.");
        if (doc.Version != 1)
            throw new InvalidDataException($"Versión de lista no reconocida: {doc.Version}.");
        doc.Items ??= [];
        foreach (var item in doc.Items)
        {
            if (item.Status is ItemStatus.OnAir or ItemStatus.Preparing)
                item.Status = ItemStatus.Ready;
            if (string.IsNullOrWhiteSpace(item.Id))
                item.Id = Guid.NewGuid().ToString("N");
        }
        return doc;
    }

    public void Save(string path)
    {
        var json = JsonSerializer.Serialize(this, JsonOptions());
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);
        File.WriteAllText(path, json);
    }

    private static JsonSerializerOptions JsonOptions() => new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
}
