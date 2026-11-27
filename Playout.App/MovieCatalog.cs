using System.IO;
using System.Text.Json;

namespace Playout;

public sealed record MovieTag(string Title, int? Year, string Genre, string Certification, bool Adult)
{
    public string Notice => Adult
        ? (string.IsNullOrWhiteSpace(Certification) ? "Solo mayores" : "+" + Certification.TrimStart('+'))
        : "";
}

public sealed class MovieCatalog
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    readonly Dictionary<string, MovieTag> _entries = new(StringComparer.OrdinalIgnoreCase);
    readonly string _path;

    public MovieCatalog()
    {
        _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "catalogo.json");
        try
        {
            if (!File.Exists(_path))
                return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, MovieTag>>(File.ReadAllText(_path), Json);
            if (loaded is null)
                return;
            foreach (var pair in loaded)
                _entries[pair.Key] = pair.Value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    public bool TryGet(string path, out MovieTag tag) => _entries.TryGetValue(Key(path), out tag!);

    public void Put(string path, MovieTag tag) => _entries[Key(path)] = tag;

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

    static string Key(string path) => path.Trim().ToLowerInvariant();

    public static bool Classify(TmdbMovieData data, string filePath)
    {
        if (data.Adult)
            return true;
        var certification = data.Certification.Trim().ToUpperInvariant().TrimStart('+');
        if (certification.Length == 0)
            return LooksAdult(filePath);
        if (certification is "R" or "NC-17" or "X" or "TV-MA" or "16" or "18" or "18A" or "VM18" or "M18" or "C" or "D")
            return true;
        var digits = new string(certification.TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var age) && age >= 16;
    }

    public static bool LooksAdult(string pathOrTitle)
    {
        var normalized = new string(pathOrTitle.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray());
        var name = " " + normalized + " ";
        string[] marks =
        [
            " +18 ", " 18+ ", " xxx ", " porno ", " pornografia ", " adulto ", " adultos ",
            " erotica ", " hentai ", " solo adultos ", " no apta ", " gore "
        ];
        return marks.Any(mark => name.Contains(mark, StringComparison.Ordinal));
    }
}
