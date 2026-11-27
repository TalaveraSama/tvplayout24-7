using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using VlcPlayer = LibVLCSharp.Shared.MediaPlayer;
using Playout.Core;

namespace Playout;

public sealed class ProgramPlayback : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly LibVLC _lib;
    private readonly VlcPlayer _player;
    private readonly VlcPlayer.LibVLCVideoFormatCb _format;
    private readonly VlcPlayer.LibVLCVideoCleanupCb _cleanup;
    private readonly VlcPlayer.LibVLCVideoLockCb _lock;
    private readonly VlcPlayer.LibVLCVideoDisplayCb _display;
    private readonly object _frameGate = new();
    private WriteableBitmap? _bitmap;
    private IntPtr _plane = IntPtr.Zero;
    private IntPtr _aligned = IntPtr.Zero;
    private int _width;
    private int _height;
    private int _pitch;
    private int _painting;
    private long _startMs;
    private LanguagePlan? _plan;
    private bool _externalSubtitle;
    private bool _live;
    private bool _disposed;
    private readonly VlcPlayer.LibVLCAudioPlayCb _audioPlay;
    private readonly VlcPlayer.LibVLCAudioPauseCb _audioPause;
    private readonly VlcPlayer.LibVLCAudioResumeCb _audioResume;
    private readonly VlcPlayer.LibVLCAudioFlushCb _audioFlush;
    private readonly VlcPlayer.LibVLCAudioDrainCb _audioDrain;
    private readonly SpeakerOutput _speaker = new();
    private readonly AudioLeveler _level = new();
    private long _lastLevelAt;

    public ProgramPlayback(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        var libVlcPath = Path.Combine(AppContext.BaseDirectory, "win-x64", "libvlc", "win-x64");
        if (!Directory.Exists(libVlcPath))
        {
            // Fallback for publish folder structure
            libVlcPath = Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64");
        }
        LibVLCSharp.Shared.Core.Initialize(libVlcPath);
        _lib = new LibVLC("--no-video-title-show", "--avcodec-hw=none");
        _player = new VlcPlayer(_lib);
        _format = FormatVideo;
        _cleanup = CleanupVideo;
        _lock = LockVideo;
        _display = DisplayVideo;
        _player.SetVideoFormatCallbacks(_format, _cleanup);
        _player.SetVideoCallbacks(_lock, null, _display);
        _audioPlay = OnAudio;
        _audioPause = (_, _) => _speaker.Pause();
        _audioResume = (_, _) => _speaker.Resume();
        _audioFlush = (_, _) => _speaker.Flush();
        _audioDrain = _ => { };
        _player.SetAudioFormat("S16N", 48000, 2);
        _player.SetAudioCallbacks(_audioPlay, _audioPause, _audioResume, _audioFlush, _audioDrain);
        _player.Playing += (_, _) => _dispatcher.BeginInvoke(ApplyLanguage);
        _player.EndReached += (_, _) => _dispatcher.BeginInvoke(() => Ended?.Invoke());
        _player.EncounteredError += (_, _) => _dispatcher.BeginInvoke(() => Failed?.Invoke("No se pudo reproducir el archivo."));
    }

    public event Action<ImageSource>? FrameReady;
    public event Action<byte[], int, int, int>? VideoFrame;
    public event Action<byte[]>? AudioPcm;
    public event Action<double, double>? Level;
    public event Action<double>? DurationKnown;
    public event Action? Ended;
    public event Action<string>? Failed;
    public event Action<string>? LanguageChosen;
    public ImageSource? Image => _bitmap;

    public double PositionSeconds
    {
        get
        {
            try
            {
                var time = _player.Time;
                return time < 0 ? 0 : time / 1000d;
            }
            catch (Exception ex) when (ex is ObjectDisposedException or VLCException)
            {
                return 0;
            }
        }
    }

    public double DurationSeconds
    {
        get
        {
            try
            {
                var length = _player.Length;
                return length < 0 ? 0 : length / 1000d;
            }
            catch (Exception ex) when (ex is ObjectDisposedException or VLCException)
            {
                return 0;
            }
        }
    }

    public void Play(string path, double startSeconds, string? subtitlePath)
    {
        Stop();
        _level.Reset();
        _player.SetAudioFormat("S16N", 48000, 2);
        var live = path.Contains("://", StringComparison.Ordinal);
        _live = live;
        var probe = live ? (Streams: Array.Empty<MediaStreamInfo>(), Duration: 0L) : Task.Run(() => Probe(path)).GetAwaiter().GetResult();
        var streams = probe.Streams;
        var durationMs = probe.Duration;
        _plan = LanguagePlanner.Choose(streams);
        _externalSubtitle = _plan.UseExternalSubtitle && !string.IsNullOrWhiteSpace(subtitlePath) && File.Exists(subtitlePath);
        _startMs = (long)Math.Max(0, startSeconds * 1000);
        if (durationMs > 0)
            _dispatcher.BeginInvoke(() => DurationKnown?.Invoke(durationMs / 1000d));

        var media = new Media(_lib, path, live ? FromType.FromLocation : FromType.FromPath);
        _player.Media = media;
        if (_externalSubtitle)
            _player.AddSlave(MediaSlaveType.Subtitle, new Uri(subtitlePath!).AbsoluteUri, true);
        _player.Play();
    }

    private static (MediaStreamInfo[] Streams, long Duration) Probe(string path)
    {
        using var probeLib = new LibVLC("--no-video-title-show", "--avcodec-hw=none");
        using var mediaProbe = new Media(probeLib, path, FromType.FromPath);
        mediaProbe.Parse(MediaParseOptions.ParseLocal).GetAwaiter().GetResult();
        var found = mediaProbe.Tracks.Select(track =>
        {
            var kind = track.TrackType switch
            {
                TrackType.Audio => "audio",
                TrackType.Text => "subtitle",
                _ => ""
            };
            return new MediaStreamInfo(track.Id, kind, track.Language ?? "", track.Description ?? "");
        }).Where(stream => stream.Kind.Length > 0).ToArray();
        return (found, mediaProbe.Duration);
    }

    public void Pause() => _player.SetPause(true);

    public void Resume() => _player.SetPause(false);

    public void Seek(double seconds)
    {
        try
        {
            _player.Time = (long)Math.Max(0, seconds * 1000);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or VLCException)
        {
        }
    }

    public void SetVolume(double zeroToOne) => _player.Volume = (int)Math.Clamp(zeroToOne * 100, 0, 100);

    public void Stop()
    {
        try
        {
            if (_player.IsPlaying)
                _player.Stop();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or VLCException)
        {
        }
        _speaker.Flush();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _player.Stop();
        _player.Dispose();
        _lib.Dispose();
        _speaker.Dispose();
        ReleasePlane();
    }

    private void ApplyLanguage()
    {
        if (_live || _plan is null)
            return;
        if (_plan.AudioTrackId is int audio)
            _player.SetAudioTrack(audio);
        if (_externalSubtitle)
        {
            // The file was selected when it was attached.
        }
        else if (_plan.SubtitleTrackId is int subtitle)
            _player.SetSpu(subtitle);
        else
            _player.SetSpu(-1);

        if (_startMs > 500)
            _player.Time = _startMs;
        var message = _plan.Message;
        if (_externalSubtitle)
            message = "Audio en inglés con subtítulos del archivo";
        else if (_plan.UseExternalSubtitle)
            message += " No hay un .srt en español junto al video.";
        LanguageChosen?.Invoke(message);
    }

    private uint FormatVideo(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        Marshal.Copy(new byte[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, chroma, 4);
        var stride = (int)((width * 4 + 31) & ~31u);
        pitches = (uint)stride;
        lines = height;
        var bytes = stride * (int)height + 64;
        lock (_frameGate)
        {
            if (_plane != IntPtr.Zero)
                Marshal.FreeHGlobal(_plane);
            _plane = Marshal.AllocHGlobal(bytes);
            _aligned = new IntPtr((_plane.ToInt64() + 31) & ~31L);
            _width = (int)width;
            _height = (int)height;
            _pitch = stride;
        }
        return 1;
    }

    private void CleanupVideo(ref IntPtr opaque) => ReleasePlane();

    private void ReleasePlane()
    {
        lock (_frameGate)
        {
            if (_plane == IntPtr.Zero)
                return;
            Marshal.FreeHGlobal(_plane);
            _plane = IntPtr.Zero;
            _aligned = IntPtr.Zero;
            _width = 0;
            _height = 0;
        }
    }

    private IntPtr LockVideo(IntPtr opaque, IntPtr planes)
    {
        lock (_frameGate)
        {
            Marshal.WriteIntPtr(planes, _aligned);
            return _aligned;
        }
    }

    private void DisplayVideo(IntPtr opaque, IntPtr picture)
    {
        byte[] copy;
        int width;
        int height;
        int pitch;
        lock (_frameGate)
        {
            if (_width == 0 || _height == 0 || _aligned == IntPtr.Zero)
                return;
            width = _width;
            height = _height;
            pitch = _pitch;
            var length = pitch * height;
            copy = new byte[length];
            Marshal.Copy(_aligned, copy, 0, length);
        }
        try
        {
            VideoFrame?.Invoke(copy, width, height, pitch);
        }
        catch (Exception)
        {
        }
        if (Interlocked.CompareExchange(ref _painting, 1, 0) != 0)
            return;
        _dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
                {
                    _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
                    FrameReady?.Invoke(_bitmap);
                }
                _bitmap.WritePixels(new Int32Rect(0, 0, width, height), copy, pitch, 0);
            }
            finally
            {
                Interlocked.Exchange(ref _painting, 0);
            }
        });
    }

    private void PublishLevel(byte[] pcm)
    {
        var now = Environment.TickCount64;
        if (now - _lastLevelAt < 90)
            return;
        _lastLevelAt = now;
        double left = 0;
        double right = 0;
        for (var index = 0; index + 3 < pcm.Length; index += 4)
        {
            var sampleLeft = Math.Abs((short)(pcm[index] | (pcm[index + 1] << 8))) / 32768.0;
            var sampleRight = Math.Abs((short)(pcm[index + 2] | (pcm[index + 3] << 8))) / 32768.0;
            if (sampleLeft > left)
                left = sampleLeft;
            if (sampleRight > right)
                right = sampleRight;
        }
        var measuredLeft = left;
        var measuredRight = right;
        _dispatcher.BeginInvoke(() => Level?.Invoke(measuredLeft, measuredRight));
    }

    private void OnAudio(IntPtr data, IntPtr samples, uint count, long pts)
    {
        var bytes = (int)count * 2 * 2;
        if (bytes <= 0 || samples == IntPtr.Zero)
            return;
        var pcm = new byte[bytes];
        Marshal.Copy(samples, pcm, 0, bytes);
        try
        {
            _level.Process(pcm);
            _speaker.Write(pcm);
            PublishLevel(pcm);
            AudioPcm?.Invoke(pcm);
        }
        catch (Exception)
        {
        }
    }
}
