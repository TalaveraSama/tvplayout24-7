using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Playout;

public sealed record YouTubeEntry(string Id, string Title, double Seconds)
{
    public string Label => string.IsNullOrWhiteSpace(Title)
        ? Id
        : Seconds > 1
            ? $"{Title}  ·  {TimeSpan.FromSeconds(Seconds):h\\:mm\\:ss}"
            : Title;
}

public static class YouTubeSource
{
    public static Process? Active { get; set; }

    public static string CacheFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "youtube");

    public static string? FindTool()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe");
        if (File.Exists(beside))
            return beside;
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
            return null;
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "yt-dlp.exe");
            if (File.Exists(candidate))
                return candidate;
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var winget = Path.Combine(local, "Microsoft", "WinGet", "Links", "yt-dlp.exe");
        return File.Exists(winget) ? winget : null;
    }

    public static async Task<(List<YouTubeEntry> Entries, string? Title, string? Error)> ListAsync(string url, string? browser, CancellationToken cancellationToken)
    {
        var tool = FindTool();
        if (tool is null)
            return ([], null, "Falta yt-dlp. Instálalo con: winget install yt-dlp.yt-dlp");
        var psi = NewStart(tool);
        psi.ArgumentList.Add("--flat-playlist");
        psi.ArgumentList.Add("-J");
        psi.ArgumentList.Add("--no-warnings");
        if (browser is not null)
        {
            psi.ArgumentList.Add("--cookies-from-browser");
            psi.ArgumentList.Add(browser);
        }
        psi.ArgumentList.Add(url);
        using var process = Process.Start(psi);
        Active = process;
        if (process is null)
            return ([], null, "No se pudo ejecutar yt-dlp.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var json = await output;
        var error = await errors;
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(json))
            return ([], null, Shorten(error, json));
        var parsed = Parse(json);
        return (parsed.Entries, parsed.Title, null);
    }

    public static async Task<(string? File, string? Error)> DownloadAsync(string url, string id, string? browser, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var tool = FindTool();
        if (tool is null)
            return (null, "Falta yt-dlp.");
        Directory.CreateDirectory(CacheFolder);
        var psi = NewStart(tool);
        var arguments = new List<string>
        {
            "-f", "bv*[height<=1080]+ba/b[height<=1080]/b",
            "--merge-output-format", "mp4",
            "--no-playlist",
            "--no-warnings",
            "--newline"
        };
        if (browser is not null)
        {
            arguments.Add("--cookies-from-browser");
            arguments.Add(browser);
        }
        arguments.Add("-o");
        arguments.Add(Path.Combine(CacheFolder, id + ".%(ext)s"));
        arguments.Add(url);
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        using var process = Process.Start(psi);
        Active = process;
        if (process is null)
            return (null, "No se pudo ejecutar yt-dlp.");
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        while (true)
        {
            var line = await process.StandardOutput.ReadLineAsync(cancellationToken);
            if (line is null)
                break;
            if (line.StartsWith("[download]", StringComparison.Ordinal) || line.StartsWith("[Merger]", StringComparison.Ordinal))
                progress?.Report(line.Replace("[download]", "Descargando").Replace("[Merger]", "Uniendo").Trim());
        }
        await process.WaitForExitAsync(cancellationToken);
        var error = await errors;
        if (process.ExitCode != 0)
            return (null, Shorten(error, ""));
        var file = FindDownloaded(id);
        return file is null ? (null, "yt-dlp terminó pero no dejó archivo en la caché.") : (file, null);
    }

    public static async Task<(int Files, string? Error)> DownloadSeriesAsync(string url, string folder, string? browser, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var tool = FindTool();
        if (tool is null)
            return (0, "Falta yt-dlp.");
        Directory.CreateDirectory(folder);
        var psi = NewStart(tool);
        var arguments = new List<string>
        {
            "-f", "bv*[height<=1080]+ba/b[height<=1080]/b",
            "--merge-output-format", "mp4",
            "--yes-playlist",
            "--no-warnings",
            "--newline",
            "--download-archive", Path.Combine(folder, ".archive"),
            "-o", Path.Combine(folder, "%(playlist_index)03d - %(title).80s.%(ext)s")
        };
        if (browser is not null)
        {
            arguments.Add("--cookies-from-browser");
            arguments.Add(browser);
        }
        arguments.Add(url);
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);
        using var process = Process.Start(psi);
        Active = process;
        if (process is null)
            return (0, "No se pudo ejecutar yt-dlp.");
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        while (true)
        {
            var line = await process.StandardOutput.ReadLineAsync(cancellationToken);
            if (line is null)
                break;
            if (line.StartsWith("[download]", StringComparison.Ordinal))
                progress?.Report(line.Replace("[download]", "Descargando").Trim());
        }
        await process.WaitForExitAsync(cancellationToken);
        var error = await errors;
        var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.mp4").Length : 0;
        if (process.ExitCode != 0 && files == 0)
            return (0, Shorten(error, ""));
        return (files, process.ExitCode == 0 ? null : Shorten(error, ""));
    }

    public static string? FindDownloaded(string id)
    {
        if (!Directory.Exists(CacheFolder))
            return null;
        return Directory.GetFiles(CacheFolder, id + ".*")
            .Where(path => !path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(path => new FileInfo(path).Length)
            .FirstOrDefault();
    }

    static ProcessStartInfo NewStart(string tool) => new(tool)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };

    static (List<YouTubeEntry> Entries, string? Title) Parse(string json)
    {
        var entries = new List<YouTubeEntry>();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var title = Text(root, "title");
        if (root.TryGetProperty("entries", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in list.EnumerateArray())
            {
                var entry = Read(row);
                if (entry is not null)
                    entries.Add(entry);
            }
            return (entries, title);
        }
        var single = Read(root);
        if (single is not null)
            entries.Add(single);
        return (entries, title);
    }

    static YouTubeEntry? Read(JsonElement row)
    {
        var id = Text(row, "id");
        if (string.IsNullOrWhiteSpace(id))
            return null;
        var title = Text(row, "title") ?? id;
        double seconds = 0;
        if (row.TryGetProperty("duration", out var duration) && duration.ValueKind == JsonValueKind.Number)
            seconds = duration.GetDouble();
        return new YouTubeEntry(id, title, seconds);
    }

    static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static string Shorten(string first, string second)
    {
        var text = string.IsNullOrWhiteSpace(first) ? second : first;
        text = text.Trim();
        if (text.Length == 0)
            return "yt-dlp no devolvió datos.";
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines.Length > 0 ? lines[^1].Trim() : text;
    }
}
