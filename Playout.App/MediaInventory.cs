using System.IO;
using System.Text.Json;

namespace Playout;

public sealed class MediaInventoryItem
{
    public string Path { get; set; } = "";
    public long Length { get; set; }
}

public sealed class MediaInventoryFolder
{
    public DateTime SavedAt { get; set; }
    public List<MediaInventoryItem> Items { get; set; } = [];
}

public sealed class MediaInventory
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    readonly Dictionary<string, MediaInventoryFolder> _folders = new(StringComparer.OrdinalIgnoreCase);
    readonly string _path;

    public MediaInventory()
    {
        _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "inventario.json");
        try
        {
            if (!File.Exists(_path))
                return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, MediaInventoryFolder>>(File.ReadAllText(_path), Json);
            if (loaded is null)
                return;
            foreach (var pair in loaded)
                _folders[pair.Key] = pair.Value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    public List<(string Path, long Length)>? Get(string folder)
    {
        if (!_folders.TryGetValue(Key(folder), out var entry))
            return null;
        if (DateTime.UtcNow - entry.SavedAt > MaxAge)
            return null;
        return entry.Items.Select(item => (item.Path, item.Length)).ToList();
    }

    public void Put(string folder, IEnumerable<(string Path, long Length)> items)
    {
        _folders[Key(folder)] = new MediaInventoryFolder
        {
            SavedAt = DateTime.UtcNow,
            Items = items.Select(item => new MediaInventoryItem { Path = item.Path, Length = item.Length }).ToList()
        };
        Save();
    }

    public void Forget(string folder)
    {
        _folders.Remove(Key(folder));
        Save();
    }

    void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(_path, JsonSerializer.Serialize(_folders, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    static string Key(string folder) => folder.Trim().TrimEnd('\\', '/').ToLowerInvariant();
}
