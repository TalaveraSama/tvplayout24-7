using System.Text.RegularExpressions;

namespace Playout.Core;

public static class TmdbQuery
{
    public static (int? MovieId, string Text, int? Year) Parse(string raw)
    {
        var source = raw.Trim();
        var link = Regex.Match(source, @"movie/(\d+)", RegexOptions.IgnoreCase);
        if (link.Success && int.TryParse(link.Groups[1].Value, out var fromLink) && fromLink > 0)
            return (fromLink, "", null);
        if (int.TryParse(source, out var only) && only > 0)
            return (only, "", null);
        var (title, year) = MovieTitle.FromFileName(source);
        return (null, title, year);
    }
}
