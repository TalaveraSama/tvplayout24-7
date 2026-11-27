using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using Playout.Core;

namespace Playout;

public sealed record TmdbChoice(int Id, string Title, string Line, int? Year)
{
    public string Label => Year is int year ? Title + " (" + year + ")" : Title;

    public override string ToString() => Label;
}

public sealed record TmdbMatch(string Title, string Line, string? OriginalTitle, int? Year);

public sealed record TmdbMovieData(string Title, int? Year, string Genre, string Certification, bool Adult);

public sealed class TmdbClient
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public async Task<IReadOnlyList<TmdbChoice>> SearchAsync(string query, string apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Falta la clave de TMDB. Está en Opciones.");
        var (movieId, title, year) = TmdbQuery.Parse(query);
        if (movieId is int id)
        {
            var one = await ReadMovieAsync(id, apiKey, cancellationToken);
            return one is null ? [] : [one];
        }

        var search = "https://api.themoviedb.org/3/search/movie?language=es-ES&include_adult=false&query="
            + Uri.EscapeDataString(title);
        if (year is int releaseYear)
            search += "&year=" + releaseYear;
        var body = await GetAsync(search, apiKey, cancellationToken);
        var found = JsonSerializer.Deserialize<SearchResponse>(body, Json);
        return (found?.Results ?? [])
            .Where(item => item.Id > 0 && !string.IsNullOrWhiteSpace(item.Title))
            .OrderByDescending(item => YearOf(item.ReleaseDate) == year)
            .ThenByDescending(item => item.Popularity)
            .Take(8)
            .Select(item => new TmdbChoice(item.Id, item.Title!.Trim(), LineFor(item.OriginalTitle, YearOf(item.ReleaseDate), null), YearOf(item.ReleaseDate)))
            .ToArray();
    }

    public async Task<TmdbMatch> DetailsAsync(TmdbChoice choice, string apiKey, CancellationToken cancellationToken)
    {
        var detailsUrl = "https://api.themoviedb.org/3/movie/" + choice.Id + "?language=es-ES";
        string body;
        try
        {
            body = await GetAsync(detailsUrl, apiKey, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return new TmdbMatch(choice.Title, choice.Line, null, choice.Year);
        }
        var details = JsonSerializer.Deserialize<DetailsResponse>(body, Json);
        var title = string.IsNullOrWhiteSpace(details?.Title) ? choice.Title : details.Title.Trim();
        var year = YearOf(details?.ReleaseDate) ?? choice.Year;
        return new TmdbMatch(title, LineFor(details?.OriginalTitle, year, details?.Tagline), details?.OriginalTitle, year);
    }

    public async Task<TmdbMatch?> FindAsync(string mediaPath, string apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Falta la clave de TMDB.");

        var (query, year) = MovieTitle.FromFileName(mediaPath);
        var search = "https://api.themoviedb.org/3/search/movie?language=es-ES&include_adult=false&query="
            + Uri.EscapeDataString(query);
        if (year is int releaseYear)
            search += "&year=" + releaseYear;

        var body = await GetAsync(search, apiKey, cancellationToken);
        var found = JsonSerializer.Deserialize<SearchResponse>(body, Json);
        var hit = Choose(found?.Results, query, year);
        if (hit?.Id is not int id)
            return null;

        var detailsUrl = "https://api.themoviedb.org/3/movie/" + id + "?language=es-ES";
        string detailsBody;
        try
        {
            detailsBody = await GetAsync(detailsUrl, apiKey, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return new TmdbMatch(hit.Title ?? query, LineFor(hit.OriginalTitle, year, null), hit.OriginalTitle, year);
        }

        var details = JsonSerializer.Deserialize<DetailsResponse>(detailsBody, Json);
        var title = string.IsNullOrWhiteSpace(details?.Title) ? hit.Title ?? query : details.Title;
        var original = details?.OriginalTitle ?? hit.OriginalTitle;
        var movieYear = YearOf(details?.ReleaseDate) ?? year;
        return new TmdbMatch(title, LineFor(original, movieYear, details?.Tagline), original, movieYear);
    }

    public async Task<TmdbMovieData?> LookupAsync(string mediaPath, string apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return null;
        var (query, year) = MovieTitle.FromFileName(mediaPath);
        var search = "https://api.themoviedb.org/3/search/movie?language=es-ES&include_adult=false&query="
            + Uri.EscapeDataString(query);
        if (year is int releaseYear)
            search += "&year=" + releaseYear;
        var body = await GetAsync(search, apiKey, cancellationToken);
        var found = JsonSerializer.Deserialize<SearchResponse>(body, Json);
        var hit = Choose(found?.Results, query, year);
        if (hit?.Id is not int id)
            return null;
        var detailsUrl = "https://api.themoviedb.org/3/movie/" + id + "?language=es-ES&append_to_response=release_dates";
        var detailsBody = await GetAsync(detailsUrl, apiKey, cancellationToken);
        var details = JsonSerializer.Deserialize<DetailsResponse>(detailsBody, Json);
        if (details is null)
            return null;
        var title = string.IsNullOrWhiteSpace(details.Title) ? query : details.Title.Trim();
        var movieYear = YearOf(details.ReleaseDate) ?? year;
        return new TmdbMovieData(title, movieYear, GenreOf(details.Genres), CertificationOf(details.ReleaseDates), details.Adult);
    }

    private static string GenreOf(List<GenreItem>? genres)
    {
        var names = (genres ?? [])
            .Select(genre => genre.Name?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Take(3)
            .Select(name => name!)
            .ToArray();
        return string.Join(" / ", names);
    }

    private static string CertificationOf(ReleaseDates? dates)
    {
        string[] order = ["ES", "MX", "AR", "CL", "CO", "US"];
        foreach (var country in order)
        {
            var row = dates?.Results?.FirstOrDefault(item => string.Equals(item.Country, country, StringComparison.OrdinalIgnoreCase));
            var certification = row?.Entries?.FirstOrDefault(entry => !string.IsNullOrWhiteSpace(entry.Certification))?.Certification;
            if (!string.IsNullOrWhiteSpace(certification))
                return certification.Trim();
        }
        return "";
    }

    private static SearchItem? Choose(List<SearchItem>? results, string query, int? year)
    {
        if (results is null || results.Count == 0)
            return null;
        return results
            .OrderByDescending(item => string.Equals(item.Title, query, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => YearOf(item.ReleaseDate) == year)
            .ThenByDescending(item => item.Popularity)
            .First();
    }

    private static string LineFor(string? original, int? year, string? tagline)
    {
        if (!string.IsNullOrWhiteSpace(tagline))
            return tagline.Trim();
        if (!string.IsNullOrWhiteSpace(original) && year is int value)
            return original.Trim() + " · " + value;
        return original?.Trim() ?? "";
    }

    private static int? YearOf(string? releaseDate)
    {
        if (releaseDate is null || releaseDate.Length < 4)
            return null;
        return int.TryParse(releaseDate.AsSpan(0, 4), out var year) ? year : null;
    }

    private async Task<TmdbChoice?> ReadMovieAsync(int id, string apiKey, CancellationToken cancellationToken)
    {
        var body = await GetAsync("https://api.themoviedb.org/3/movie/" + id + "?language=es-ES", apiKey, cancellationToken);
        var details = JsonSerializer.Deserialize<DetailsResponse>(body, Json);
        if (details is null || string.IsNullOrWhiteSpace(details.Title))
            return null;
        var year = YearOf(details.ReleaseDate);
        return new TmdbChoice(id, details.Title.Trim(), LineFor(details.OriginalTitle, year, details.Tagline), year);
    }

    private async Task<string> GetAsync(string url, string apiKey, CancellationToken cancellationToken)
    {
        var key = apiKey.Trim();
        using var request = new HttpRequestMessage(HttpMethod.Get, WithKey(url, key));
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (key.Contains('.', StringComparison.Ordinal))
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadError(body) ?? "TMDB no aceptó la búsqueda.");
        return body;
    }

    private static string WithKey(string url, string key)
    {
        if (key.Contains('.', StringComparison.Ordinal))
            return url;
        return url + (url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "api_key=" + Uri.EscapeDataString(key);
    }

    private static string? ReadError(string body)
    {
        try
        {
            var error = JsonSerializer.Deserialize<ErrorResponse>(body, Json);
            return error?.StatusMessage;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class SearchResponse
    {
        public List<SearchItem>? Results { get; set; }
    }

    private sealed class SearchItem
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        [JsonPropertyName("original_title")]
        public string? OriginalTitle { get; set; }
        [JsonPropertyName("release_date")]
        public string? ReleaseDate { get; set; }
        public double Popularity { get; set; }
    }

    private sealed class DetailsResponse
    {
        public string? Title { get; set; }
        [JsonPropertyName("original_title")]
        public string? OriginalTitle { get; set; }
        [JsonPropertyName("release_date")]
        public string? ReleaseDate { get; set; }
        public string? Tagline { get; set; }
        public bool Adult { get; set; }
        public List<GenreItem>? Genres { get; set; }
        [JsonPropertyName("release_dates")]
        public ReleaseDates? ReleaseDates { get; set; }
    }

    private sealed class GenreItem
    {
        public string? Name { get; set; }
    }

    private sealed class ReleaseDates
    {
        public List<ReleaseCountry>? Results { get; set; }
    }

    private sealed class ReleaseCountry
    {
        [JsonPropertyName("iso_3166_1")]
        public string? Country { get; set; }
        [JsonPropertyName("release_dates")]
        public List<ReleaseEntry>? Entries { get; set; }
    }

    private sealed class ReleaseEntry
    {
        public string? Certification { get; set; }
    }

    private sealed class ErrorResponse
    {
        [JsonPropertyName("status_message")]
        public string? StatusMessage { get; set; }
    }
}
