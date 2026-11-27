namespace Playout.Core;

public sealed record MediaStreamInfo(int Id, string Kind, string Language, string Name);

public sealed record LanguagePlan(int? AudioTrackId, int? SubtitleTrackId, bool UseExternalSubtitle, string Message);

public static class LanguagePlanner
{
    public static LanguagePlan Choose(IEnumerable<MediaStreamInfo> streams)
    {
        var list = streams as IReadOnlyList<MediaStreamInfo> ?? streams.ToList();
        var audio = list.Where(stream => stream.Kind == "audio").ToList();
        var subtitles = list.Where(stream => stream.Kind == "subtitle").ToList();
        var spanishAudio = audio.FirstOrDefault(stream => IsSpanish(stream.Language, stream.Name));
        if (spanishAudio is not null)
            return new LanguagePlan(spanishAudio.Id, null, false, "Audio en español");

        var englishAudio = audio.FirstOrDefault(stream => IsEnglish(stream.Language, stream.Name)) ?? audio.FirstOrDefault();
        var spanishSubtitle = subtitles.FirstOrDefault(stream => IsSpanish(stream.Language, stream.Name));
        if (spanishSubtitle is not null)
            return new LanguagePlan(englishAudio?.Id, spanishSubtitle.Id, false, "Audio en inglés con subtítulos");

        return new LanguagePlan(englishAudio?.Id, null, true, "Audio en inglés. Hace falta un subtítulo en español.");
    }

    public static bool IsSpanish(string? language, string? name)
    {
        var lang = Normalize(language);
        if (lang is "es" or "spa" or "esp" || lang.StartsWith("es-", StringComparison.Ordinal) || lang.StartsWith("spa", StringComparison.Ordinal))
            return true;
        var label = Normalize(name);
        return label.Contains("español", StringComparison.Ordinal)
            || label.Contains("espanol", StringComparison.Ordinal)
            || label.Contains("spanish", StringComparison.Ordinal)
            || label.Contains("latino", StringComparison.Ordinal)
            || label.Contains("castellano", StringComparison.Ordinal);
    }

    public static bool IsEnglish(string? language, string? name)
    {
        var lang = Normalize(language);
        if (lang is "en" or "eng" || lang.StartsWith("en-", StringComparison.Ordinal))
            return true;
        var label = Normalize(name);
        return label.Contains("english", StringComparison.Ordinal)
            || label.Contains("ingles", StringComparison.Ordinal)
            || label.Contains("inglés", StringComparison.Ordinal);
    }

    private static string Normalize(string? value) => (value ?? "").Trim().ToLowerInvariant();
}
