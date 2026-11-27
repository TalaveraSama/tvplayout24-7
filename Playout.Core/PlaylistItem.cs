using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Playout.Core;

public enum ItemStatus
{
    Ready,
    Preparing,
    OnAir,
    Aired,
    Skipped,
    Absent,
    Interrupted
}

public sealed class PlaylistItem : INotifyPropertyChanged
{
    private string _title = "";
    private string _mediaPath = "";
    private string _subtitle = "";
    private string _subtitlePath = "";
    private string _gender = "";
    private string _type = "Video";
    private bool _checked = true;
    private double _inSeconds;
    private double _outSeconds;
    private double _framesPerSecond = 25;
    private ItemStatus _status = ItemStatus.Ready;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public string MediaPath
    {
        get => _mediaPath;
        set
        {
            if (Set(ref _mediaPath, value))
                OnPropertyChanged(nameof(MediaName));
        }
    }

    public string Subtitle
    {
        get => _subtitle;
        set => Set(ref _subtitle, value);
    }

    public string SubtitlePath
    {
        get => _subtitlePath;
        set
        {
            if (Set(ref _subtitlePath, value))
                OnPropertyChanged(nameof(SubtitleName));
        }
    }

    public bool Checked
    {
        get => _checked;
        set => Set(ref _checked, value);
    }

    public string Gender
    {
        get => _gender;
        set => Set(ref _gender, value);
    }

    public string Type
    {
        get => _type;
        set => Set(ref _type, value);
    }

    public string Slot { get; set; } = "";

    public DateTime? StartsAt { get; set; }

    public double InSeconds
    {
        get => _inSeconds;
        set
        {
            if (Set(ref _inSeconds, value))
            {
                OnPropertyChanged(nameof(DurationText));
                OnPropertyChanged(nameof(InText));
            }
        }
    }

    public double OutSeconds
    {
        get => _outSeconds;
        set
        {
            if (Set(ref _outSeconds, value))
            {
                OnPropertyChanged(nameof(DurationText));
                OnPropertyChanged(nameof(OutText));
            }
        }
    }

    [JsonIgnore]
    public double FramesPerSecond
    {
        get => _framesPerSecond;
        set
        {
            if (Set(ref _framesPerSecond, value <= 0 ? 25 : value))
            {
                OnPropertyChanged(nameof(DurationText));
                OnPropertyChanged(nameof(InText));
                OnPropertyChanged(nameof(OutText));
            }
        }
    }

    public ItemStatus Status
    {
        get => _status;
        set
        {
            if (Set(ref _status, value))
                OnPropertyChanged(nameof(StatusText));
        }
    }

    [JsonIgnore]
    public string MediaName => string.IsNullOrWhiteSpace(MediaPath) ? "" : Path.GetFileName(MediaPath);

    [JsonIgnore]
    public string SubtitleName => string.IsNullOrWhiteSpace(SubtitlePath) ? "" : Path.GetFileName(SubtitlePath);

    [JsonIgnore]
    public string InText => Timecode.Format(InSeconds, FramesPerSecond);

    [JsonIgnore]
    public string OutText => OutSeconds <= InSeconds ? "" : Timecode.Format(OutSeconds, FramesPerSecond);

    [JsonIgnore]
    public string DurationText
    {
        get
        {
            if (OutSeconds <= InSeconds)
                return "";
            return Timecode.Format(OutSeconds - InSeconds, FramesPerSecond);
        }
    }

    [JsonIgnore]
    public string StatusText => Status switch
    {
        ItemStatus.Ready => "Listo",
        ItemStatus.Preparing => "Preparando",
        ItemStatus.OnAir => "Al aire",
        ItemStatus.Aired => "Emitido",
        ItemStatus.Skipped => "Saltado",
        ItemStatus.Absent => "Ausente",
        ItemStatus.Interrupted => "Interrumpido",
        _ => Status.ToString()
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
