using System.IO;
using System.Text.Json;

namespace Playout;

public sealed class MediaIndex
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    readonly Dictionary<string, double> _entries = new(StringComparer.OrdinalIgnoreCase);
    readonly string _path;

    public MediaIndex()
    {
        _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "medios.json");
        try
        {
            if (!File.Exists(_path))
                return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(_path), Json);
            if (loaded is null)
                return;
            foreach (var pair in loaded)
                _entries[pair.Key] = pair.Value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    public bool TryGet(string path, long length, out double seconds) =>
        _entries.TryGetValue(Key(path, length), out seconds);

    public void Put(string path, long length, double seconds) => _entries[Key(path, length)] = seconds;

    public void Save()
    {
        try
        {
            var folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            File.WriteAllText(_path, JsonSerializer.Serialize(_entries, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    static string Key(string path, long length) => path.Trim().ToLowerInvariant() + "|" + length;
}
