using System.Text.RegularExpressions;

namespace Playout.Core;

public static class MovieTitle
{
    public static (string Title, int? Year) FromFileName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        int? year = null;
        var yearMatch = Regex.Match(name, @"[\(\[]((?:19|20)\d{2})[\)\]]");
        if (yearMatch.Success && int.TryParse(yearMatch.Groups[1].Value, out var parsed))
            year = parsed;

        var cleaned = Regex.Replace(name, @"[\[\(].*?[\]\)]", " ");
        cleaned = Regex.Replace(cleaned, @"\b(1080p|720p|2160p|480p|4k|bluray|blu-ray|webrip|web-dl|webdl|hdrip|dvdrip|x264|x265|h264|h265|aac|dts|hdr|sdr)\b", " ", RegexOptions.IgnoreCase);
        cleaned = cleaned.Replace('.', ' ').Replace('_', ' ').Replace('-', ' ');
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        if (cleaned.Length == 0)
            cleaned = name;
        return (cleaned, year);
    }

    public static string OnScreen(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return "";
        var cleaned = title.Trim();
        cleaned = Regex.Replace(cleaned, @"\s*[\[\(]\s*(?:19|20)\d{2}\s*[\]\)]", "");
        cleaned = Regex.Replace(cleaned, @"\s+\[[^\]]+\]", "");
        cleaned = Regex.Replace(cleaned, @"\s+(?:19|20)\d{2}\s*$", "");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        return cleaned.Length == 0 ? title.Trim() : cleaned;
    }
}
