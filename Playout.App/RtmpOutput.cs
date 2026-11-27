using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;

namespace Playout;

public sealed class RtmpOutput : IDisposable
{
    public const int Width = 1280;
    public const int Height = 720;
    const int Fps = 25;
    const int AudioSampleRate = 48000;
    const int AudioChannels = 2;
    int _outWidth = Width;
    int _outHeight = Height;
    readonly object _gate = new();
    readonly object _pictureGate = new();
    readonly ConcurrentQueue<byte[]> _audio = new();
    readonly AutoResetEvent _audioReady = new(false);
    byte[] _frame = new byte[Width * Height * 4];
    readonly byte[] _silence = new byte[AudioSampleRate / Fps * AudioChannels * 2];
    readonly Queue<byte[]> _audioDelay = new();
    int _audioDelayFrames = 0; // 0-10 frames
    byte[]? _latest;
    byte[]? _logo;
    byte[]? _banner;
    int _logoWidth;
    int _logoHeight;
    int _bannerWidth;
    int _bannerHeight;
    int _sourceWidth;
    int _sourceHeight;
    int _sourcePitch;
    int _logoX = 24;
    int _logoY = 24;
    int _logoBoxW = 160;
    int _logoBoxH = 120;
    int _bannerX = 24;
    int _bannerY = Height - 140;
    NamedPipeServerStream? _videoPipe;
    NamedPipeServerStream? _audioPipe;
    Process? _ffmpeg;
    Thread? _videoThread;
    Thread? _audioThread;
    volatile bool _running;
    bool _recording;
    bool _stopping;
    bool _disposed;

    public event Action<string>? Stopped;
    public bool IsRunning => _running;
    public int FrameWidth => _outWidth;
    public int FrameHeight => _outHeight;
    
    /// <summary>Retardo de audio en frames (0-10). Cada frame = 40 ms a 25 fps.</summary>
    public int AudioDelayFrames
    {
        get => _audioDelayFrames;
        set => _audioDelayFrames = Math.Clamp(value, 0, 10);
    }

    public static bool TryProfile(string? name, out int width, out int height, out int kbps) =>
        StreamProfiles.TryResolve(name, out width, out height, out kbps);

    public void UseFrame(int width, int height)
    {
        if (_running || width < 2 || height < 2)
            return;
        _outWidth = width & ~1;
        _outHeight = height & ~1;
        _frame = new byte[_outWidth * _outHeight * 4];
    }
    volatile bool _closing;
    int _dead;

    public void SubmitVideo(byte[] bgra, int width, int height, int pitch)
    {
        if (!_running || width <= 0 || height <= 0 || pitch < width * 4 || bgra.Length < pitch * height)
            return;
        lock (_pictureGate)
        {
            _latest = bgra;
            _sourceWidth = width;
            _sourceHeight = height;
            _sourcePitch = pitch;
        }
    }

    public void SubmitAudio(byte[] pcm)
    {
        if (!_running || pcm.Length < 4)
            return;
        while (_audio.Count > 40 && _audio.TryDequeue(out _))
        {
        }
        _audio.Enqueue(pcm);
        _audioReady.Set();
    }

    public void SetLogo(byte[]? bgra, int width, int height)
    {
        lock (_pictureGate)
        {
            _logo = bgra;
            _logoWidth = width;
            _logoHeight = height;
        }
    }

    public void MoveLogo(int x, int y, int boxWidth, int boxHeight)
    {
        _logoX = x;
        _logoY = y;
        _logoBoxW = Math.Max(2, boxWidth);
        _logoBoxH = Math.Max(2, boxHeight);
    }

    public void MoveBanner(int x, int y)
    {
        _bannerX = x;
        _bannerY = y;
    }

    public void SetBanner(byte[]? bgra, int width, int height)
    {
        lock (_pictureGate)
        {
            _banner = bgra;
            _bannerWidth = width;
            _bannerHeight = height;
        }
    }

    public string? Start(IReadOnlyList<string> urls, int videoKbps, string? recordFile = null)
    {
        lock (_gate)
        {
            if (_disposed)
                return "La salida ya se cerró.";
            if (_running)
                return "La transmisión ya está en marcha.";
            if (urls.Count == 0 && recordFile is null)
                return "No hay destinos activos.";
            var ffmpeg = FindFfmpeg();
            if (ffmpeg is null)
                return "No encuentro ffmpeg. Instálalo y vuelve a abrir Playout.";
            var id = Environment.ProcessId;
            var videoName = "playout-v-" + id;
            var audioName = "playout-a-" + id;
            var frameBytes = _outWidth * _outHeight * 4;
            if (_frame.Length != frameBytes)
                _frame = new byte[frameBytes];
            _videoPipe = new NamedPipeServerStream(videoName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 65536);
            _audioPipe = new NamedPipeServerStream(audioName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 65536);
            var logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "stream.log");
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            var psi = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardInput = false
            };
            Add(psi, "-hide_banner", "-loglevel", "warning", "-y");
            Add(psi, "-f", "rawvideo", "-pix_fmt", "bgra", "-video_size", _outWidth + "x" + _outHeight, "-framerate", Fps.ToString());
            Add(psi, "-i", @"\\.\pipe\" + videoName);
            Add(psi, "-f", "s16le", "-sample_rate", "48000", "-ac", "2");
            Add(psi, "-i", @"\\.\pipe\" + audioName);
            var kbps = videoKbps < 800 ? 4500 : videoKbps;
            Add(psi, "-map", "0:v", "-map", "1:a");
            Add(psi, "-c:v", "libx264", "-preset", _outWidth >= 1920 ? "ultrafast" : "veryfast", "-tune", "zerolatency", "-pix_fmt", "yuv420p");
            Add(psi, "-b:v", kbps + "k", "-maxrate", kbps + "k", "-bufsize", (kbps * 2) + "k");
            Add(psi, "-g", "50", "-keyint_min", "50", "-sc_threshold", "0", "-bf", "0");
            Add(psi, "-c:a", "aac", "-b:a", "160k", "-ar", "44100", "-ac", "2");
            if (recordFile is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(recordFile)!);
                Add(psi, "-f", "mpegts", "-y", recordFile);
                _recording = true;
            }
            else
            {
                AddOutput(psi, urls);
            }
            _ffmpeg = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _ffmpeg.Exited += (_, _) =>
            {
                if (!_stopping)
                    NoteDead(_recording ? "La grabación se detuvo." : "El destino cortó la señal. Abre el directo y pulsa Iniciar otra vez.");
            };
            try
            {
                if (!_ffmpeg.Start())
                    return Fail("FFmpeg no arrancó.");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return Fail(ex.Message);
            }
            _ = Task.Run(() => Drain(_ffmpeg, logPath));
            var videoWait = _videoPipe.WaitForConnectionAsync();
            var audioWait = _audioPipe.WaitForConnectionAsync();
            try
            {
                if (!videoWait.Wait(8000))
                    return Fail("FFmpeg no se conectó al video.");
                Array.Clear(_frame);
                var until = DateTime.UtcNow.AddSeconds(8);
                while (!audioWait.IsCompleted && DateTime.UtcNow < until)
                {
                    _videoPipe.Write(_frame, 0, _frame.Length);
                    Thread.Sleep(40);
                }
                if (!audioWait.Wait(1000))
                    return Fail("FFmpeg no se conectó al audio.");
                _audioPipe.Write(_silence, 0, _silence.Length);
            }
            catch (Exception ex) when (ex is AggregateException or IOException or ObjectDisposedException)
            {
                return Fail("FFmpeg no se conectó a la salida.");
            }
            if (_ffmpeg.HasExited)
                return Fail("FFmpeg se cerró al conectar. Revisa la dirección y la clave.");
            _dead = 0;
            _running = true;
            _videoThread = new Thread(PumpVideo) { IsBackground = true, Name = "playout-video" };
            _audioThread = new Thread(PumpAudio) { IsBackground = true, Name = "playout-audio" };
            _videoThread.Start();
            _audioThread.Start();
            return null;
        }
    }

    public void Stop() => Shutdown(kill: true);

    public void Dispose()
    {
        Shutdown(kill: true);
        _disposed = true;
    }

    void PumpVideo()
    {
        var next = Stopwatch.GetTimestamp();
        var step = Stopwatch.Frequency / Fps;
        while (_running)
        {
            byte[]? source = null;
            byte[]? logo = null;
            byte[]? banner = null;
            int sw = 0, sh = 0, pitch = 0, lw = 0, lh = 0, bw = 0, bh = 0;
            lock (_pictureGate)
            {
                source = _latest;
                sw = _sourceWidth;
                sh = _sourceHeight;
                pitch = _sourcePitch;
                logo = _logo;
                lw = _logoWidth;
                lh = _logoHeight;
                banner = _banner;
                bw = _bannerWidth;
                bh = _bannerHeight;
            }
            if (source is null)
                Array.Clear(_frame);
            else
                Fit(source, sw, sh, pitch, _frame, _outWidth, _outHeight);
            if (logo is not null && lw > 0 && lh > 0)
                BlendBox(logo, lw, lh, lw * 4, _frame, _logoX, _logoY, _logoBoxW, _logoBoxH, _outWidth, _outHeight);
            if (banner is not null && bw > 0 && bh > 0)
                Blend(banner, bw, bh, bw * 4, _frame, _bannerX, _bannerY, _outWidth, _outHeight);
            try
            {
                _videoPipe?.Write(_frame, 0, _frame.Length);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                NoteDead("Se cortó el video de la transmisión.");
                break;
            }
            next += step;
            var wait = next - Stopwatch.GetTimestamp();
            if (wait > 0)
                Thread.Sleep((int)(wait * 1000 / Stopwatch.Frequency));
            else
                next = Stopwatch.GetTimestamp();
        }
    }

    void PumpAudio()
    {
        var pending = new List<byte>(48000);
        var frame = _silence.Length;
        while (_running)
        {
            while (_audio.TryDequeue(out var chunk))
            {
                var length = chunk.Length - (chunk.Length % 4);
                for (var i = 0; i < length; i++)
                    pending.Add(chunk[i]);
            }
            while (pending.Count >= frame)
            {
                var block = pending.GetRange(0, frame).ToArray();
                pending.RemoveRange(0, frame);
                if (_audioDelayFrames > 0)
                {
                    _audioDelay.Enqueue(block);
                    if (_audioDelay.Count <= _audioDelayFrames)
                        block = _silence;
                    else
                        block = _audioDelay.Dequeue();
                }
                try
                {
                    _audioPipe?.Write(block, 0, block.Length);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    NoteDead("Se cortó el audio de la transmisión.");
                    return;
                }
            }
            if (_audioReady.WaitOne(80))
                continue;
            if (pending.Count > 0)
                continue;
            try
            {
                _audioPipe?.Write(_silence, 0, _silence.Length);
            }
            catch (IOException)
            {
                NoteDead("Se cortó el audio de la transmisión.");
                break;
            }
        }
    }

    void Shutdown(bool kill)
    {
        _stopping = true;
        _closing = true;
        _running = false;
        _audioReady.Set();
        try
        {
            _videoPipe?.Dispose();
            _audioPipe?.Dispose();
        }
        catch (IOException)
        {
        }
        _videoPipe = null;
        _audioPipe = null;
        if (kill && _ffmpeg is { HasExited: false })
        {
            try
            {
                _ffmpeg.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }
        _ffmpeg?.Dispose();
        _ffmpeg = null;
        _closing = false;
        _stopping = false;
        _recording = false;
        while (_audio.TryDequeue(out _))
        {
        }
    }

    string Fail(string message)
    {
        Shutdown(kill: true);
        return message;
    }

    static void Drain(Process process, string logPath)
    {
        try
        {
            var text = process.StandardError.ReadToEnd();
            if (text.Length > 0)
                File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss") + " " + text + Environment.NewLine);
        }
        catch (IOException)
        {
        }
    }

    static void Add(ProcessStartInfo psi, params string[] args)
    {
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
    }

    static void AddOutput(ProcessStartInfo psi, IReadOnlyList<string> urls)
    {
        if (urls.Count == 1 && (urls[0].StartsWith("udp://", StringComparison.OrdinalIgnoreCase) || urls[0].StartsWith("srt://", StringComparison.OrdinalIgnoreCase)))
        {
            Add(psi, "-f", "mpegts", urls[0]);
            return;
        }
        if (urls.Count == 1)
        {
            Add(psi, "-f", "flv", "-flvflags", "no_duration_filesize", urls[0]);
            return;
        }
        Add(psi, "-f", "tee", BuildTee(urls));
    }

    static string BuildTee(IReadOnlyList<string> urls)
    {
        var parts = new string[urls.Count];
        for (var i = 0; i < urls.Count; i++)
        {
            var url = urls[i];
            var mux = url.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("srt://", StringComparison.OrdinalIgnoreCase) ? "mpegts" : "flv";
            var flags = mux == "flv" ? ":flvflags=no_duration_filesize" : "";
            parts[i] = "[f=" + mux + flags + ":onfail=ignore]" + Escape(url);
        }
        return string.Join("|", parts);
    }

    void NoteDead(string message)
    {
        if (_closing || System.Threading.Interlocked.Exchange(ref _dead, 1) == 1)
            return;
        _running = false;
        Stopped?.Invoke(message);
    }

    static string Escape(string url)
    {
        var builder = new StringBuilder(url.Length + 8);
        foreach (var character in url)
        {
            if (character is '\\' or ':' or '|' or '[' or ']' or ',')
                builder.Append('\\');
            builder.Append(character);
        }
        return builder.ToString();
    }

    static void Fit(byte[] source, int width, int height, int pitch, byte[] destination, int outWidth, int outHeight)
    {
        Array.Clear(destination);
        var scale = Math.Min(outWidth / (double)width, outHeight / (double)height);
        var targetWidth = Math.Max(2, (int)(width * scale)) & ~1;
        var targetHeight = Math.Max(2, (int)(height * scale)) & ~1;
        var originX = (outWidth - targetWidth) / 2;
        var originY = (outHeight - targetHeight) / 2;
        for (var y = 0; y < targetHeight; y++)
        {
            var sourceY = y * height / targetHeight;
            var sourceRow = sourceY * pitch;
            var destRow = ((originY + y) * outWidth + originX) * 4;
            for (var x = 0; x < targetWidth; x++)
            {
                var sourceX = x * width / targetWidth;
                var from = sourceRow + sourceX * 4;
                var to = destRow + x * 4;
                if ((uint)from + 3 >= (uint)source.Length)
                    continue;
                destination[to] = source[from];
                destination[to + 1] = source[from + 1];
                destination[to + 2] = source[from + 2];
                destination[to + 3] = 255;
            }
        }
    }

    static void BlendBox(byte[] source, int width, int height, int pitch, byte[] destination, int originX, int originY, int boxWidth, int boxHeight, int outWidth, int outHeight)
    {
        if (boxWidth < 2 || boxHeight < 2 || width < 1 || height < 1)
            return;
        for (var y = 0; y < boxHeight; y++)
        {
            var destY = originY + y;
            if (destY < 0 || destY >= outHeight)
                continue;
            var sourceY = y * height / boxHeight;
            for (var x = 0; x < boxWidth; x++)
            {
                var destX = originX + x;
                if (destX < 0 || destX >= outWidth)
                    continue;
                var sourceX = x * width / boxWidth;
                var from = sourceY * pitch + sourceX * 4;
                if ((uint)from + 3 >= (uint)source.Length)
                    continue;
                var alpha = source[from + 3] / 255d;
                if (alpha <= 0)
                    continue;
                var to = (destY * outWidth + destX) * 4;
                destination[to] = (byte)(source[from] * alpha + destination[to] * (1 - alpha));
                destination[to + 1] = (byte)(source[from + 1] * alpha + destination[to + 1] * (1 - alpha));
                destination[to + 2] = (byte)(source[from + 2] * alpha + destination[to + 2] * (1 - alpha));
                destination[to + 3] = 255;
            }
        }
    }

    static void Blend(byte[] source, int width, int height, int pitch, byte[] destination, int originX, int originY, int outWidth, int outHeight)
    {
        for (var y = 0; y < height; y++)
        {
            var destY = originY + y;
            if (destY < 0 || destY >= outHeight)
                continue;
            for (var x = 0; x < width; x++)
            {
                var destX = originX + x;
                if (destX < 0 || destX >= outWidth)
                    continue;
                var from = y * pitch + x * 4;
                if ((uint)from + 3 >= (uint)source.Length)
                    continue;
                var alpha = source[from + 3] / 255d;
                if (alpha <= 0)
                    continue;
                var to = (destY * outWidth + destX) * 4;
                destination[to] = (byte)(source[from] * alpha + destination[to] * (1 - alpha));
                destination[to + 1] = (byte)(source[from + 1] * alpha + destination[to + 1] * (1 - alpha));
                destination[to + 2] = (byte)(source[from + 2] * alpha + destination[to + 2] * (1 - alpha));
                destination[to + 3] = 255;
            }
        }
    }

    static string? FindFfmpeg()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(local))
            return local;
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
            return null;
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }
}
