namespace Playout.Core;

public static class SubtitleFiles
{
    private static readonly string[] PreferredSuffixes =
    [
        ".es.srt", ".spa.srt", ".esp.srt", ".es-es.srt", ".es-mx.srt", ".es-419.srt",
        ".spanish.srt", ".espanol.srt", ".español.srt", ".es.ass", ".spa.ass"
    ];

    public static string? Find(string mediaPath)
    {
        var folder = Path.GetDirectoryName(mediaPath);
        var stem = Path.GetFileNameWithoutExtension(mediaPath);
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(stem) || !Directory.Exists(folder))
            return null;

        foreach (var suffix in PreferredSuffixes)
        {
            var direct = Path.Combine(folder, stem + suffix);
            if (File.Exists(direct))
                return direct;
        }

        string[] folders = [folder, Path.Combine(folder, "Subs"), Path.Combine(folder, "Subtitles"), Path.Combine(folder, "subtitles")];
        foreach (var dir in folders)
        {
            if (!Directory.Exists(dir))
                continue;
            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            var match = files.FirstOrDefault(file => SameMovie(stem, file) && IsSpanishName(file) && IsSubtitle(file));
            if (match is not null)
                return match;
        }

        var plain = Path.Combine(folder, stem + ".srt");
        return File.Exists(plain) ? plain : null;
    }

    private static bool IsSubtitle(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".srt", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ass", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".vtt", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSpanishName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return LanguagePlanner.IsSpanish(null, name);
    }

    private static bool SameMovie(string stem, string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Contains(stem, StringComparison.OrdinalIgnoreCase)
            || stem.Contains(name, StringComparison.OrdinalIgnoreCase);
    }
}
