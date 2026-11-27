namespace Playout.Core;

public static class Timecode
{
    public static string Format(double seconds, double framesPerSecond)
    {
        if (double.IsNaN(seconds) || seconds < 0)
            return "--:--:--:--";

        var fps = framesPerSecond <= 0 ? 25d : framesPerSecond;
        var whole = (long)Math.Floor(seconds);
        var frames = (int)Math.Round((seconds - whole) * fps);
        var fpsRounded = (int)Math.Round(fps);
        if (fpsRounded < 1)
            fpsRounded = 25;
        if (frames >= fpsRounded)
        {
            whole += 1;
            frames = 0;
        }

        var hours = whole / 3600;
        var minutes = (whole % 3600) / 60;
        var secs = whole % 60;
        return $"{hours:00}:{minutes:00}:{secs:00}:{frames:00}";
    }

    public static bool TryParse(string? text, double framesPerSecond, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim().Replace(',', '.');
        if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var plain))
        {
            if (plain < 0)
                return false;
            seconds = plain;
            return true;
        }

        var parts = trimmed.Split(':');
        if (parts.Length is < 2 or > 4)
            return false;

        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out numbers[i]) || numbers[i] < 0)
                return false;
        }

        var fps = framesPerSecond <= 0 ? 25d : framesPerSecond;
        double hours = 0, minutes = 0, secs = 0, frames = 0;
        switch (numbers.Length)
        {
            case 2:
                minutes = numbers[0];
                secs = numbers[1];
                break;
            case 3:
                hours = numbers[0];
                minutes = numbers[1];
                secs = numbers[2];
                break;
            default:
                hours = numbers[0];
                minutes = numbers[1];
                secs = numbers[2];
                frames = numbers[3];
                break;
        }

        seconds = (hours * 3600d) + (minutes * 60d) + secs + (frames / fps);
        return true;
    }
}
