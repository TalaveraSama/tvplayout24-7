using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Playout.Core;
using static Playout.Core.Timecode;

namespace Playout;

public partial class MainWindow : Window
{
    private readonly PlaylistEngine _engine = new();
    private readonly ObservableCollection<PlaylistItem> _items = [];
    private readonly ObservableCollection<string> _asRun = [];
    private readonly ObservableCollection<string> _nextEvents = [];
    private readonly DispatcherTimer _clock;
    private readonly HardwareMeters _meters;
    private readonly DispatcherTimer _meterTimer;
    private readonly string _logPath;
    private readonly string _sessionPath;
    private readonly AppSession _session;
    private string? _playlistPath;
    private ProgramOutputWindow? _output;
    private OpenRequest? _previewRequest;
    private bool _advancing;
    private bool _paused;
    private bool _heldAtOut;
    private bool _waitForOpen;
    private bool _fillingEditors;
    private bool _seeking;
    private readonly TmdbClient _tmdb = new();
    private readonly MovieCatalog _catalog = new();
    private readonly MediaIndex _media = new();
    private readonly MediaInventory _inventory = new();
    private readonly RtmpOutput _rtmp = new();
    private ProgramPlayback? _program;
    private bool _syncSlider;
    private DateTime _titleHideAt = DateTime.MaxValue;
    private DateTime _idleSince = DateTime.MaxValue;
    private DateTime _titleShowAt = DateTime.MaxValue;
    private readonly Random _breakRandom = new();    private readonly List<int> _adBag = [];
    private List<AdSpot> _pod = [];
    private int _podIndex = -1;
    private bool _inBreak;
    private string? _resumePath;
    private string? _resumeSubtitle;
    private double _resumeSeconds;
    private int? _resumeIndex;
    private double _spotDuration;
    private DateTime _nextRandom = DateTime.MaxValue;
    private bool _randomArmed;

    public MainWindow()
    {
        InitializeComponent();

        Trace("ctor-ui");
        System.Windows.Application.Current.ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
        List.ItemsSource = _items;
        AsRunList.ItemsSource = _asRun;
        NextEvents.ItemsSource = _nextEvents;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout");
        Directory.CreateDirectory(folder);
        _logPath = Path.Combine(folder, "as-run.log");
        _sessionPath = Path.Combine(folder, "session.json");
        _session = AppSession.Load(_sessionPath);
        _engine.Loop = _session.Loop;
        LoopBox.IsChecked = _engine.Loop;
        VolumeSlider.Value = Math.Clamp(_session.Volume, 0.0, 1.0);
        RefreshLiveList();
        Trace("plantilla diferida");
        try
        {
            _program = new ProgramPlayback(Dispatcher);
            _program.Ended += OnProgramEnded;
            _program.Failed += message =>
            {
                _waitForOpen = false;
                if (_inBreak && _spotOpen)
                {
                    _spotOpen = false;
                    SetStatus(message);
                    AdvancePod();
                    return;
                }
                SetStatus(message);
            };
            _program.LanguageChosen += message =>
            {
                _waitForOpen = false;
                if (_inBreak)
                    _spotOpen = true;
                else
                    SetStatus(message);
            };
            _program.FrameReady += image => ProgramImage.Source = image;
            _program.Level += (left, right) =>
            {
                AudioLeft.Width = Math.Clamp(left, 0, 1) * 118;
                AudioRight.Width = Math.Clamp(right, 0, 1) * 118;
            };
            _program.DurationKnown += RememberDuration;
            _program.VideoFrame += _rtmp.SubmitVideo;
            _program.AudioPcm += _rtmp.SubmitAudio;
            _program.SetVolume(_session.Volume);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
        if (_session.Destinations is null)
            _session.Destinations = [];
        if (_session.Breaks is null)
            _session.Breaks = new AdBreakPlan();
        _session.Breaks.Spots ??= [];
        _session.Breaks.Times ??= [];
        if (_session.TitleEverySeconds < 30)
            _session.TitleEverySeconds = 180;
        if (_session.TitleHoldSeconds < 5)
            _session.TitleHoldSeconds = 12;
        TitleAutoBox.IsChecked = _session.TitleAuto;
        EveryBox.Text = Math.Max(1, _session.TitleEverySeconds / 60).ToString();
        HoldBox.Text = _session.TitleHoldSeconds.ToString();
        if (_session.TitleScale < 40)
            _session.TitleScale = 60;
        TemplateBox.SelectedIndex = _session.TitleTemplate switch
        {
            "Compacta" => 1,
            "Esquina" => 2,
            "Cinta" => 3,
            _ => 0
        };
        TitleScaleBox.Text = _session.TitleScale.ToString();
        if (_session.TitleOpacity is < 0 or > 100)
            _session.TitleOpacity = 90;
        BackHex.Text = string.IsNullOrWhiteSpace(_session.TitleBack) ? "#101828" : _session.TitleBack;
        InkHex.Text = string.IsNullOrWhiteSpace(_session.TitleInk) ? "#F4F7FB" : _session.TitleInk;
        AccentHex.Text = string.IsNullOrWhiteSpace(_session.TitleAccent) ? "#E53935" : _session.TitleAccent;
        TitleOpacitySlider.Value = _session.TitleOpacity;
        MovieFolderBox.Text = _session.MovieFolder ?? "";
        MusicFolderBox.Text = _session.MusicFolder ?? "";
        SeriesFolderBox.Text = _session.SeriesFolder ?? "";
        YtSeriesFolderBox.Text = string.IsNullOrWhiteSpace(_session.YtSeriesFolder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "series")
            : _session.YtSeriesFolder!;
        SeriesBox.IsChecked = _session.SeriesOn;
        SeriesPassesBox.Text = Math.Clamp(_session.SeriesPasses, 1, 12).ToString();
        SeriesEpisodesBox.Text = Math.Clamp(_session.SeriesEpisodes, 1, 12).ToString();
        SeriesRepeatBox.IsChecked = _session.SeriesRepeatInDay;
        SerTabPassesBox.Text = Math.Clamp(_session.SeriesPassesPerDay, 1, 12).ToString();
        SerTabEpisodesBox.Text = Math.Clamp(_session.SeriesEpisodesPerPass, 1, 12).ToString();
        SerTabRepeatPassesBox.Text = Math.Clamp(_session.SeriesRepeatPassesPerDay, 1, 12).ToString();
        if (_session.SeriesSlots.Count > 0)
        {
            var lastSeries = _session.SeriesSlots[^1];
            SerTabTitleBox.Text = lastSeries.Name;
            SerTabFolderBox.Text = lastSeries.Root;
            SerTabHourBox.Text = lastSeries.Start.ToString(@"hh\:mm");
            SerTabPassesBox.Text = lastSeries.PassesPerDay.ToString();
            SerTabEpisodesBox.Text = lastSeries.EpisodesPerPass.ToString();
            SerTabRepeatPassesBox.Text = lastSeries.RepeatPassesPerDay.ToString();
        }
        MixMusicBox.IsChecked = _session.MixMusic;
        if (!DayLoopPlanner.AllowedDays.Contains(_session.ScheduleDays))
            _session.ScheduleDays = 7;
        var musicHour = Math.Clamp(_session.MusicHour ?? 20, 0, 23);
        MusicHourBox.Text = musicHour.ToString();
        var savedDays = Array.IndexOf(DayLoopPlanner.AllowedDays, _session.ScheduleDays);
        DaysBox.SelectedIndex = savedDays >= 0 ? savedDays : 0;
        AdultNightBox.IsChecked = _session.AdultNightOnly;
        AdultHourBox.Text = Math.Clamp(_session.AdultHour, 0, 23).ToString();
        OutputSizeBox.ItemsSource = StreamProfiles.All;
        ApplyOutputProfile(ResolveStartupProfile(), announce: false);
        ApplyTitleLook();
        ProgramStage.SizeChanged += (_, _) => PlaceOverlays();
        _rtmp.Stopped += message => Dispatcher.BeginInvoke(() =>
        {
            StreamBadge.Text = "";
            SetStatus(message);
        });
        LowerThird.Visibility = Visibility.Collapsed;
        _sceneApplying = true;
        SceneList.SelectedIndex = 1;
        _sceneApplying = false;
        if (!string.IsNullOrWhiteSpace(_session.LogoPath))
            ShowLogo(_session.LogoPath);
        _clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _clock.Tick += Clock_Tick;
        _clock.Start();
        _meters = new HardwareMeters();
        _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _meterTimer.Tick += (_, _) => UpdateMeters();
        _meterTimer.Start();
        Closed += (_, _) =>
        {
            try
            {
                YouTubeSource.Active?.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }
            _output?.Close();
            _rtmp.Dispose();
            _meterTimer.Stop();
            _meters.Dispose();
            SaveSession();
            _program?.Dispose();
        };
        if (!string.IsNullOrWhiteSpace(_session.PlaylistPath) && File.Exists(_session.PlaylistPath))
        {
            Trace("antes-lista");
            LoadPlaylist(_session.PlaylistPath, announce: false);
            Trace("despues-lista");
            SyncToNow(AutomationBox.IsChecked == true);
            Trace("despues-sync");
        }
        else
            BindDocument();
        Trace("ctor-fin");
        if (_session.Mode247)
            SetMode247(true);
    }

    private double Fps => _engine.Document.FramesPerSecond <= 0 ? 25 : _engine.Document.FramesPerSecond;

    private void BindDocument()
    {
        _items.Clear();
        foreach (var item in _engine.Document.Items)
        {
            item.FramesPerSecond = Fps;
            _items.Add(item);
        }
        ListNameText.Text = _engine.Document.Name;
        AutomationBox.IsChecked = _engine.Automation;
        UpdateDaySummary();
    }

    private bool _meterBusy;

    private void UpdateMeters()
    {
        if (_meterBusy)
            return;
        _meterBusy = true;
        var meters = _meters;
        _ = Task.Run(() => (Cpu: meters.Cpu(), Gpu: meters.Gpu())).ContinueWith(task =>
        {
            _meterBusy = false;
            if (!task.IsCompletedSuccessfully)
                return;
            ShowMeter(CpuBar, CpuText, task.Result.Cpu);
            ShowMeter(GpuBar, GpuText, task.Result.Gpu);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static void ShowMeter(System.Windows.Controls.Border bar, System.Windows.Controls.TextBlock text, double value)
    {
        if (value < 0)
        {
            bar.Width = 0;
            text.Text = "--";
            return;
        }
        bar.Width = Math.Clamp(value, 0, 100) / 100d * 68d;
        text.Text = Math.Round(value) + "%";
    }

    private void Clock_Tick(object? sender, EventArgs e)    {
        ClockText.Text = DateTime.Now.ToString("HH:mm:ss");
        if (++_nextTick % 12 == 0)
        {
            var tickWatch = System.Diagnostics.Stopwatch.StartNew();
            RefreshNextEvents();
            CheckLiveEvents();
            ConsiderAutoStart();
            if (tickWatch.ElapsedMilliseconds > 200) Trace("tick12 " + tickWatch.ElapsedMilliseconds + "ms");
        }
        if (_nextTick % 60 == 0)
            UpdateFooter();
        if (PreviewPlayer.Source is not null)
            PreviewClock.Text = TimeSpan.FromSeconds(Math.Max(0, PreviewPlayer.Position.TotalSeconds)).ToString(@"hh\:mm\:ss");
        var t2 = System.Diagnostics.Stopwatch.StartNew();
        UpdateBreakLabel();
        UpdateTitleCycle();
        if (t2.ElapsedMilliseconds > 200) Trace("tick-ui " + t2.ElapsedMilliseconds + "ms");
        if (_inBreak)
        {
            var spotPosition = ProgramSeconds();
            ProgramClock.Text = Timecode.Format(spotPosition, Fps);
            RemainText.Text = _spotDuration > spotPosition
                ? Timecode.Format(_spotDuration - spotPosition, Fps)
                : "--:--:--:--";
            if (!_seeking && _spotDuration > 0)
            {
                _syncSlider = true;
                SeekSlider.Maximum = Math.Max(_spotDuration, 1);
                SeekSlider.Value = Math.Clamp(spotPosition, 0, SeekSlider.Maximum);
                _syncSlider = false;
            }
            if (_spotOpen && !_advancing && !_paused && _spotDuration > 0 && spotPosition + 0.08 >= _spotDuration)
            {
                _spotOpen = false;
                AdvancePod();
            }
            return;
        }
        ConsiderBreaks();
        var position = ProgramSeconds();
        var end = ProgramEnd();
        if (_engine.OnAirIndex is not null)
        {
            ProgramClock.Text = Timecode.Format(position, Fps);
            RemainText.Text = end > position ? Timecode.Format(end - position, Fps) : "--:--:--:--";
            if (!_seeking && end > 0)
            {
                _syncSlider = true;
                SeekSlider.Maximum = Math.Max(end, 1);
                SeekSlider.Value = Math.Clamp(position, 0, SeekSlider.Maximum);
                _syncSlider = false;
            }
        }
        if (_engine.OnAirIndex is null || _advancing || _paused || _heldAtOut || _waitForOpen)
            return;
        var action = _engine.OnProgramClock(position, end);
        if (action == ClockAction.Hold)
        {
            _program?.Pause();
            _heldAtOut = true;
            SetStatus("Fin del evento. La automatización está apagada.");
            return;
        }
        if (action == ClockAction.Advance)
            Air(finished: true);
    }

    private void Insert_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Video y audio|*.mp4;*.mov;*.mxf;*.mkv;*.avi;*.wmv;*.mpg;*.mpeg;*.mp3;*.wav|Todos|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
            return;
        ApplyEditors();
        var insertAt = List.SelectedIndex;
        foreach (var file in dialog.FileNames)
        {
            var item = new PlaylistItem
            {
                Title = Path.GetFileNameWithoutExtension(file),
                MediaPath = file,
                Type = "Video",
                FramesPerSecond = Fps,
                Status = MediaExists(file) ? ItemStatus.Ready : ItemStatus.Absent
            };
            var at = insertAt >= 0 && insertAt <= _items.Count ? insertAt : _items.Count;
            _engine.Insert(at, item);
            _items.Insert(at, item);
            insertAt = at + 1;
        }
        SetStatus($"Se añadieron {dialog.FileNames.Length} medios.");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var index = List.SelectedIndex;
        if (index < 0)
            return;
        if (_engine.OnAirIndex == index)
            StopPlayers(finished: false);
        _engine.RemoveAt(index);
        _items.RemoveAt(index);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        var index = List.SelectedIndex;
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _items.Count)
            return;
        ApplyEditors();
        _engine.Move(index, target);
        var item = _items[index];
        _items.RemoveAt(index);
        _items.Insert(target, item);
        List.SelectedIndex = target;
    }

    private void Prepare_Click(object sender, RoutedEventArgs e)
    {
        ApplyEditors();
        var index = List.SelectedIndex;
        if (index < 0)
        {
            SetStatus("Selecciona un evento para prepararlo.");
            return;
        }
        var item = _engine.Document.Items[index];
        if (!MediaExists(item.MediaPath))
        {
            _engine.MarkAbsent(index);
            SetStatus("El archivo no está.");
            return;
        }
        var cue = _engine.Prepare(index);
        if (cue is null)
            return;
        Open(PreviewPlayer, cue, play: false);
        List.SelectedIndex = index;
        RefreshNext();
        SetStatus("Preparado: " + item.Title);
    }

    private void Take_Click(object sender, RoutedEventArgs e)
    {
        ApplyEditors();
        Air(finished: false);
    }

    private void Air(bool finished)
    {
        if (_inBreak)
            ClearBreak();
        if (_advancing)
            return;
        _advancing = true;
        try
        {
            var finishedFlag = finished;
            for (var attempt = 0; attempt < _items.Count + 1; attempt++)
            {
                var cue = _engine.Take(finishedFlag);
                finishedFlag = false;
                if (cue is null)
                {
                    StopPlayers(finished);
                    SetStatus(finished ? "Fin de la lista." : "No hay siguiente evento.");
                    AirBadge.Text = "DETENIDO";
                    RefreshNext();
                    return;
                }
                if (!MediaExists(cue.Path))
                {
                    _engine.MarkAbsent(cue.Index);
                    continue;
                }
                _paused = false;
                _heldAtOut = false;
                var item = _engine.Document.Items[cue.Index];
                ShowGraphic(item);
                ArmTitles();
                AirBadge.Text = "AL AIRE";
                AirPill.Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x23, 0x30));
                AirBadge.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20));
                AttachKnownSubtitle(item);
                PlayProgram(cue, item.SubtitlePath);
                Note($"{item.Title} al aire");
                if (!_randomArmed && _session.Breaks.RandomEnabled)
                {
                    _nextRandom = DateTime.Now.AddMinutes(AdBreakPlanner.ClampMinutes(_session.Breaks.EveryMinutes));
                    _randomArmed = true;
                }
                var preview = _engine.PreviewCue();
                if (preview is not null && MediaExists(preview.Path))
                    Open(PreviewPlayer, preview, play: false);
                else
                {
                    PreviewPlayer.Stop();
                    PreviewPlayer.Source = null;
                }
                List.SelectedIndex = cue.Index;
                RefreshNext();
                SaveQuiet();
                SetStatus("Al aire: " + item.Title);
                return;
            }
        }
        finally
        {
            _advancing = false;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopPlayers(finished: _heldAtOut);

    private bool _recordingProgram;

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recordingProgram)
        {
            _rtmp.Stop();
            _recordingProgram = false;
            RecordButton.Content = "GRABAR PROGRAMA";
            SetStatus("Grabación detenida.");
            return;
        }
        if (_rtmp.IsRunning)
        {
            SetStatus("Detén la transmisión antes de grabar.");
            return;
        }
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Playout");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "programa-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".ts");
        RecordButton.Content = "PREPARANDO…";
        SetStatus("Preparando grabación…");
        var error = await Task.Run(() => _rtmp.Start([], _session.StreamVideoKbps, file));
        if (error is null)
        {
            _recordingProgram = true;
            RecordButton.Content = "DETENER GRABACIÓN";
            SetStatus("Grabando el programa en " + file);
        }
        else
        {
            RecordButton.Content = "GRABAR PROGRAMA";
            SetStatus(error);
        }
    }

    private void StopPlayers(bool finished)
    {
        _program?.Stop();
        ClearBreak();
        ProgramImage.Source = null;
        _engine.Stop(finished);
        _paused = false;
        _heldAtOut = false;
        _waitForOpen = false;
        AirBadge.Text = "DETENIDO";
        AirPill.Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x23, 0x30));
        AirBadge.Foreground = new SolidColorBrush(Color.FromRgb(0x8D, 0x9A, 0xAE));
        OnAirTitle.Text = "";
        OnAirSubtitle.Text = "";
        NextTitle.Text = "";
        NextLine.Text = "";
        HideTitles();
        ProgramClock.Text = "00:00:00:00";
        RemainText.Text = "--:--:--:--";
        AudioLeft.Width = 0;
        AudioRight.Width = 0;
        RefreshNext();
        _randomArmed = false;
        _nextRandom = DateTime.MaxValue;
        SetStatus(finished ? "Evento emitido." : "Playout detenido.");
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_inBreak)
        {
            AdvancePod();
            return;
        }
        var index = List.SelectedIndex;
        if (index < 0)
            return;
        var wasOnAir = _engine.OnAirIndex == index;
        _engine.Skip(index);
        if (wasOnAir)
            Air(finished: false);
        else if (_engine.PreviewCue() is { } preview && MediaExists(preview.Path))
            Open(PreviewPlayer, preview, play: false);
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.OnAirIndex is null && !_inBreak)
            return;
        if (_paused)
        {
            _program?.Resume();
            _paused = false;
            SetStatus("Reanudado.");
            return;
        }
        _program?.Pause();
        _paused = true;
        SetStatus("Pausa.");
    }

    private void Automation_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _engine.Automation = AutomationBox.IsChecked == true;
    }

    private void Loop_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _engine.Loop = LoopBox.IsChecked == true;
        SaveSession();
    }

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (List.SelectedIndex < 0)
            return;
        ApplyEditors();
        var item = _engine.Document.Items[List.SelectedIndex];
        item.Checked = true;
        _engine.Arm(List.SelectedIndex);
        Air(finished: false);
    }

    private void Output_Click(object sender, RoutedEventArgs e)
    {
        if (_output is not null)
        {
            _output.Close();
            _output = null;
            SetStatus("Salida de programa cerrada.");
            return;
        }
        var screens = Monitors.All();
        var index = _session.Monitor;
        if (screens.Count == 0)
        {
            SetStatus("No hay una pantalla disponible.");
            return;
        }
        if (index < 0 || index >= screens.Count)
            index = 0;
        _output = new ProgramOutputWindow(ProgramStage);
        _output.Closed += (_, _) => _output = null;
        _output.PlaceOn(screens[index]);
        SaveSession();
        SetStatus("Programa en pantalla completa. Esc cierra esa ventana.");
    }

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OptionsWindow(_session) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        _session.TmdbApiKey = dialog.ApiKey;
        _session.Volume = dialog.Volume;
        _session.Monitor = dialog.Monitor;
        _session.TitleAuto = dialog.ShowGraphic;
        _session.TitleEverySeconds = dialog.EverySeconds;
        _session.TitleHoldSeconds = dialog.HoldSeconds;
        _session.Cg = _session.TitleAuto;
        TitleAutoBox.IsChecked = _session.TitleAuto;
        EveryBox.Text = Math.Max(1, _session.TitleEverySeconds / 60).ToString();
        HoldBox.Text = _session.TitleHoldSeconds.ToString();
        _program?.SetVolume(dialog.Volume);
        if (!_session.TitleAuto || _engine.OnAirIndex is null)
            HideTitles();
        else
            ArmTitles();
        if (string.IsNullOrWhiteSpace(dialog.LogoPath))
        {
            LogoImage.Source = null;
            LogoImage.Visibility = Visibility.Collapsed;
            _session.LogoPath = null;
            _rtmp.SetLogo(null, 0, 0);
        }
        else
            ShowLogo(dialog.LogoPath);
        SetMode247(dialog.Mode247);
        SaveSession();
        SetStatus("Opciones guardadas.");
    }

    private void Streams_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new StreamWindow(_session.Destinations, _session.StreamVideoKbps, _session.StreamAudioDelayFrames) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        _session.Destinations = dialog.Destinations.ToList();
        _session.StreamVideoKbps = dialog.VideoKbps;
        _session.StreamAudioDelayFrames = dialog.AudioDelayFrames;
        _rtmp.AudioDelayFrames = dialog.AudioDelayFrames;
        var match = StreamProfiles.All.FirstOrDefault(profile => profile.Kbps == dialog.VideoKbps);
        if (match is not null)
            ApplyOutputProfile(match.Key, announce: false);
        SaveSession();
        SetStatus("Destinos de transmisión guardados.");
    }

    private async void StreamStart_Click(object sender, RoutedEventArgs e)
    {
        if (_rtmp.IsRunning)
        {
            SetStatus("La transmisión ya está en marcha.");
            return;
        }
        var urls = _session.Destinations.Where(item => item.Enabled).Select(StreamAddress.Build).Where(url => !string.IsNullOrWhiteSpace(url)).Cast<string>().ToList();
        if (urls.Count == 0)
        {
            SetStatus("En Transmisión → Destinos agrega YouTube, OBS, vMix u otra plataforma.");
            return;
        }
        SetStatus("Conectando la transmisión…");
        var kbps = _session.StreamVideoKbps;
        var error = await Task.Run(() => _rtmp.Start(urls, kbps));
        if (error is null)
        {
            StreamBadge.Text = "EN VIVO";
            SetStatus("Transmitiendo a " + urls.Count + (urls.Count == 1 ? " destino." : " destinos."));
            PublishBanner();
        }
        else
        {
            StreamBadge.Text = "";
            SetStatus(error);
        }
    }

    private void StreamStop_Click(object sender, RoutedEventArgs e)
    {
        _rtmp.Stop();
        StreamBadge.Text = "";
        SetStatus("Transmisión detenida.");
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _engine.ResetFinished();
        RefreshNext();
        SetStatus("Estados reiniciados.");
    }

    private void MarkIn_Click(object sender, RoutedEventArgs e) => MarkPoint(isOut: false);

    private void MarkOut_Click(object sender, RoutedEventArgs e) => MarkPoint(isOut: true);

    private void BackMinute_Click(object sender, RoutedEventArgs e) => Nudge(-60);

    private void ForwardMinute_Click(object sender, RoutedEventArgs e) => Nudge(60);

    private void Seek_Start(object sender, MouseButtonEventArgs e) => _seeking = true;

    private void Seek_End(object sender, MouseButtonEventArgs e)
    {
        try
        {
            _program?.Seek(SeekSlider.Value);
        }
        catch (InvalidOperationException)
        {
        }
        _seeking = false;
    }

    private void Seek_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncSlider || !_seeking || !IsLoaded)
            return;
        _program?.Seek(SeekSlider.Value);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Lista de playout|*.playlist.json|Lista XTV (*.xsc)|*.xsc|JSON|*.json" };
        if (dialog.ShowDialog(this) != true)
            return;
        if (Path.GetExtension(dialog.FileName).Equals(".xsc", StringComparison.OrdinalIgnoreCase))
            ImportXsc(dialog.FileName);
        else
            LoadPlaylist(dialog.FileName, announce: true);
    }

    /// <summary>Importa una lista nativa de XTV Suite (.xsc) al formato interno.</summary>
    private void ImportXsc(string path)
    {
        try
        {
            var clips = XscPlaylist.Read(path);
            if (clips.Count == 0)
            {
                SetStatus("La lista .xsc no tiene clips.");
                return;
            }
            StopPlayers(finished: false);
            var document = new PlaylistDocument
            {
                Name = Path.GetFileNameWithoutExtension(path),
                FramesPerSecond = Fps
            };
            foreach (var clip in clips)
            {
                document.Items.Add(new PlaylistItem
                {
                    Title = clip.Title,
                    MediaPath = clip.Path,
                    Gender = clip.Gender,
                    Subtitle = clip.Gender,
                    Type = clip.IsLive ? "Live" : string.IsNullOrWhiteSpace(clip.Type) ? "Video" : clip.Type,
                    InSeconds = clip.MarkIn,
                    OutSeconds = clip.MarkOut,
                    StartsAt = clip.StartsAt is { } start && start.Year > 1901 ? start : null,
                    Status = MediaExists(clip.Path) ? ItemStatus.Ready : ItemStatus.Absent
                });
            }
            _engine.Replace(document);
            _engine.Loop = LoopBox.IsChecked == true;
            _playlistPath = null;
            BindDocument();
            SaveSession();
            SetStatus($"Lista XTV importada: {clips.Count} clips.");
        }
        catch (Exception ex)
        {
            SetStatus("No se pudo importar la lista .xsc: " + ex.Message);
        }
    }
    private void LoadPlaylist(string path, bool announce)
    {
        try
        {
            StopPlayers(finished: false);
            _engine.Replace(PlaylistDocument.Load(path));
            _engine.Loop = LoopBox.IsChecked == true;
            _playlistPath = path;
            BindDocument();
            SaveSession();
            if (announce)
                SetStatus("Lista abierta.");
            else
                SetStatus("Lista recuperada.");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    private void Epg_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0)
        {
            SetStatus("No hay programación para exportar.");
            return;
        }
        if (_items.All(item => item.StartsAt is null))
        {
            SetStatus("Esta lista no tiene horarios guardados. Vuelve a generarla con «Escanear y armar» y exporta de nuevo.");
            return;
        }
        var name = string.IsNullOrWhiteSpace(_engine.Document.Name) ? "guia" : _engine.Document.Name;
        var dialog = new SaveFileDialog
        {
            Filter = "Guía XMLTV|*.xml",
            FileName = name + ".xml"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            var count = EpgWriter.Write(_items, _engine.Document.Name, dialog.FileName);
            SetStatus($"EPG generado: {count} programas en {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex)
        {
            SetStatus("No se pudo generar el EPG: " + ex.Message);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ApplyEditors();
        if (string.IsNullOrWhiteSpace(_playlistPath))
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Lista de playout|*.playlist.json",
                FileName = "lista.playlist.json"
            };
            if (dialog.ShowDialog(this) != true)
                return;
            _playlistPath = dialog.FileName;
        }
        try
        {
            _engine.Document.Name = Path.GetFileNameWithoutExtension(_playlistPath);
            _engine.Document.Save(_playlistPath);
            ListNameText.Text = _engine.Document.Name;
            SetStatus("Lista guardada.");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _fillingEditors = true;
        if (List.SelectedItem is PlaylistItem item)
        {
            TitleBox.Text = item.Title;
            SubtitleBox.Text = item.Subtitle;
            GenderBox.Text = item.Gender;
            InBox.Text = item.InText;
            OutBox.Text = item.OutText;
            var source = string.IsNullOrWhiteSpace(item.MediaPath) ? item.Title : item.MediaPath;
            SearchBox.Text = MovieTitle.FromFileName(source).Title;
            TmdbResults.ItemsSource = null;
        }
        else
        {
            TitleBox.Text = "";
            SubtitleBox.Text = "";
            GenderBox.Text = "";
            InBox.Text = "";
            OutBox.Text = "";
            SearchBox.Text = "";
            TmdbResults.ItemsSource = null;
        }
        _fillingEditors = false;
        UpdateMediaInfo();
    }

    private void UpdateMediaInfo()
    {
        if (List.SelectedItem is not PlaylistItem item)
        {
            InfoTitle.Text = "—";
            InfoLine.Text = "";
            InfoDuration.Text = "";
            InfoMedia.Text = "";
            InfoState.Text = "";
            return;
        }
        InfoTitle.Text = string.IsNullOrWhiteSpace(item.Title) ? item.MediaName : item.Title;
        InfoLine.Text = string.Join(" · ", new[] { item.Subtitle, item.Gender }.Where(text => !string.IsNullOrWhiteSpace(text)));
        InfoDuration.Text = item.DurationText.Length > 0
            ? "Duración: " + item.DurationText
            : item.OutSeconds > 0
                ? "Duración: " + TimeSpan.FromSeconds(item.OutSeconds).ToString(@"hh\:mm\:ss")
                : "Duración: —";
        InfoMedia.Text = item.MediaName;
        InfoState.Text = item.StatusText;
        InfoTech.Text = "";
        InfoAudio.Text = "";
        _ = ProbeInfoAsync(item.MediaPath);
    }

    private void ApplyEditors()
    {
        if (_fillingEditors || List.SelectedItem is not PlaylistItem item)
            return;
        item.Title = TitleBox.Text.Trim();
        item.Subtitle = SubtitleBox.Text.Trim();
        item.Gender = GenderBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(item.Type))
            item.Type = "Video";
        if (Timecode.TryParse(InBox.Text, Fps, out var start))
            item.InSeconds = start;
        if (string.IsNullOrWhiteSpace(OutBox.Text))
            item.OutSeconds = 0;
        else if (Timecode.TryParse(OutBox.Text, Fps, out var end))
            item.OutSeconds = end;
        if (_engine.OnAirIndex is int air && air >= 0 && air < _items.Count && ReferenceEquals(_items[air], item))
            ShowGraphic(item);
    }

    private void Open(MediaElement player, Cue cue, bool play)
    {
        var request = new OpenRequest(Math.Max(0, cue.InSeconds), play);
        _previewRequest = request;
        player.Stop();
        player.Source = new Uri(Path.GetFullPath(cue.Path));
    }

    private void PlayProgram(Cue cue, string? subtitlePath)
    {
        if (_program is null)
        {
            SetStatus("El reproductor no está listo.");
            return;
        }
        _waitForOpen = true;
        _program.SetVolume(_session.Volume);
        try
        {
            _program.Play(cue.Path, cue.InSeconds, subtitlePath);
        }
        catch (Exception ex)
        {
            _waitForOpen = false;
            SetStatus(ex.Message);
        }
    }

    private void OnProgramEnded()
    {
        if (_inBreak)
        {
            if (!_spotOpen)
                return;
            _spotOpen = false;
            _waitForOpen = false;
            AdvancePod();
            return;
        }
        _waitForOpen = false;
        if (_advancing || _engine.OnAirIndex is null)
            return;
        if (_engine.Automation)
            Air(finished: true);
        else
        {
            _heldAtOut = true;
            AirBadge.Text = "AL AIRE";
            SetStatus("Fin de archivo. La automatización está apagada.");
        }
    }

    private void RememberDuration(double duration)
    {
        if (duration <= 0)
            return;
        if (_inBreak)
        {
            _spotDuration = duration;
            if (_podIndex >= 0 && _podIndex < _pod.Count)
                _pod[_podIndex].Seconds = duration;
            return;
        }
        if (_engine.OnAirIndex is not int row)
            return;
        var item = _engine.Document.Items[row];
        if (item.OutSeconds <= item.InSeconds)
        {
            item.OutSeconds = duration;
            SaveQuiet();
        }
    }

    private void AttachKnownSubtitle(PlaylistItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.SubtitlePath) && File.Exists(item.SubtitlePath))
            return;
        var found = SubtitleFiles.Find(item.MediaPath);
        if (found is null)
            return;
        item.SubtitlePath = found;
        SaveQuiet();
    }

    private async void SearchTitle_Click(object sender, RoutedEventArgs e)
    {
        var key = _session.TmdbApiKey ?? "";
        if (key.Length == 0)
        {
            SetStatus("Abre Opciones y pega la clave API de themoviedb.org.");
            return;
        }
        var query = SearchBox.Text.Trim();
        if (query.Length == 0)
        {
            SetStatus("Escribe el nombre de la película.");
            return;
        }
        try
        {
            var hits = await _tmdb.SearchAsync(query, key, CancellationToken.None);
            TmdbResults.ItemsSource = hits;
            TmdbResults.SelectedIndex = hits.Count > 0 ? 0 : -1;
            SetStatus(hits.Count == 0
                ? "TMDB no encontró ese nombre."
                : "Elige el título y pulsa Poner en la lista. El archivo no se modifica.");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    private async void ApplyTitle_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not PlaylistItem item)
        {
            SetStatus("Selecciona la película de la lista.");
            return;
        }
        if (TmdbResults.SelectedItem is TmdbChoice choice)
        {
            try
            {
                var match = await _tmdb.DetailsAsync(choice, _session.TmdbApiKey ?? "", CancellationToken.None);
                TitleBox.Text = match.Title;
                if (!string.IsNullOrWhiteSpace(match.Line))
                    SubtitleBox.Text = match.Line;
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                return;
            }
        }
        ApplyEditors();
        SaveQuiet();
        if (_engine.OnAirIndex is int air && air >= 0 && air < _items.Count && ReferenceEquals(_items[air], item))
            ShowGraphic(item);
        SetStatus("«" + item.Title + "» quedó en la lista. El archivo de la película no se modificó.");
    }

    private void Title_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || List.SelectedItem is not PlaylistItem item)
            return;
        ApplyEditors();
        SaveQuiet();
        if (_engine.OnAirIndex is int air && air >= 0 && air < _items.Count && ReferenceEquals(_items[air], item))
            ShowGraphic(item);
    }

    private void AttachSubtitle_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not PlaylistItem item)
        {
            SetStatus("Selecciona el evento al que quieres unir el subtítulo.");
            return;
        }
        var dialog = new OpenFileDialog { Filter = "Subtítulos|*.srt;*.ass;*.vtt|Todos|*.*" };
        if (dialog.ShowDialog(this) != true)
            return;
        item.SubtitlePath = dialog.FileName;
        SaveQuiet();
        SetStatus("Subtítulo asociado: " + item.SubtitleName);
    }

    private void AddMovie_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            SetStatus("Escribe el título de la película.");
            return;
        }
        if (string.IsNullOrWhiteSpace(FileBox.Text) || !File.Exists(FileBox.Text))
        {
            SetStatus("Selecciona un archivo de video válido.");
            return;
        }
        var item = new PlaylistItem
        {
            Title = TitleBox.Text.Trim(),
            MediaPath = FileBox.Text.Trim(),
            Subtitle = SubtitleBox.Text.Trim(),
            Gender = GenderBox.Text.Trim(),
            Type = "Película",
            InSeconds = ParseTimecode(InBox.Text),
            OutSeconds = ParseTimecode(OutBox.Text),
            Status = ItemStatus.Ready
        };
        if (!string.IsNullOrWhiteSpace(SubtitleFileBox.Text) && File.Exists(SubtitleFileBox.Text))
            item.SubtitlePath = SubtitleFileBox.Text.Trim();
        var at = _items.Count;
        _engine.Insert(at, item);
        _items.Insert(at, item);
        SaveQuiet();
        SetStatus("Película agregada: " + item.Title);
        UpdateDaySummary();
    }

    private double ParseTimecode(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        text = text.Trim();
        // Try HH:mm:ss:ff (frames at 25fps)
        if (TimeSpan.TryParseExact(text, "hh\\:mm\\:ss\\:ff", System.Globalization.CultureInfo.InvariantCulture, out var ts1))
            return ts1.TotalSeconds;
        // Try HH:mm:ss
        if (TimeSpan.TryParseExact(text, "hh\\:mm\\:ss", System.Globalization.CultureInfo.InvariantCulture, out var ts2))
            return ts2.TotalSeconds;
        // Try HH:mm:ss.fff
        if (TimeSpan.TryParseExact(text, "hh\\:mm\\:ss\\.fff", System.Globalization.CultureInfo.InvariantCulture, out var ts3))
            return ts3.TotalSeconds;
        // Try seconds as double
        if (double.TryParse(text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var sec))
            return sec;
        return 0;
    }

    private void PickFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Archivos de video|*.mp4;*.mkv;*.mov;*.avi;*.ts;*.m4v;*.webm;*.flv;*.wmv|Todos los archivos|*.*",
            Title = "Seleccionar archivo de video"
        };
        if (dlg.ShowDialog() == true)
            FileBox.Text = dlg.FileName;
    }

    private void PickSubtitle_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Archivos de subtítulos|*.srt;*.ass;*.ssa;*.vtt;*.sub|Todos los archivos|*.*",
            Title = "Seleccionar archivo de subtítulos"
        };
        if (dlg.ShowDialog() == true)
            SubtitleFileBox.Text = dlg.FileName;
    }

    private void AddSeries_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SeriesTitleBox.Text))
        {
            SetStatus("Escribe el nombre de la serie.");
            return;
        }
        if (string.IsNullOrWhiteSpace(SeriesFolderBox.Text) || !Directory.Exists(SeriesFolderBox.Text))
        {
            SetStatus("Selecciona una carpeta con episodios.");
            return;
        }
        if (!TimeSpan.TryParseExact(SeriesHourBox.Text.Trim(), ["h\\:mm", "hh\\:mm"], System.Globalization.CultureInfo.InvariantCulture, out var start))
        {
            SetStatus("Hora no válida. Usa HH:mm, por ejemplo 20:00.");
            return;
        }
        var episodes = int.TryParse(SeriesEpisodesBox.Text.Trim(), out var ep) ? Math.Clamp(ep, 1, 12) : 1;
        var passes = int.TryParse(SeriesPassesBox.Text.Trim(), out var pa) ? Math.Clamp(pa, 1, 12) : 2;
        var name = SeriesTitleBox.Text.Trim();
        var gender = SeriesGenderBox.Text.Trim();
        var root = SeriesFolderBox.Text.Trim();
        var repeatPasses = int.TryParse(SerTabRepeatPassesBox.Text.Trim(), out var repeatCount) ? Math.Clamp(repeatCount, 0, Math.Max(0, passes - 1)) : Math.Min(1, Math.Max(0, passes - 1));
        SerTabTitleBox.Text = name;
        SerTabGenderBox.Text = gender;
        SerTabFolderBox.Text = root;
        SerTabHourBox.Text = start.ToString(@"hh\:mm");
        SerTabPassesBox.Text = passes.ToString();
        SerTabEpisodesBox.Text = episodes.ToString();
        SerTabRepeatPassesBox.Text = repeatPasses.ToString();

        // Crear SeriesSlot para la programación
        var existingSlotIndex = _session.SeriesSlots.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var slot = new SeriesSlot(name, root, start, passes, episodes, repeatPasses > 0, repeatPasses);
        if (existingSlotIndex >= 0)
            _session.SeriesSlots[existingSlotIndex] = slot;
        else
            _session.SeriesSlots.Add(slot);
        _session.SeriesPassesPerDay = passes;
        _session.SeriesEpisodesPerPass = episodes;
        _session.SeriesRepeatPassesPerDay = repeatPasses;
        _session.SeriesFolder = root;
        _session.SeriesOn = true;
        SeriesBox.IsChecked = true;
        SeriesFolderBox.Text = root;

        SaveSession();
        SetStatus("Serie «" + name + "» guardada: " + episodes + " episodio(s) nuevo(s)/día, " + passes + " pase(s), " + repeatPasses + " repetición(es). Pulsa «Escanear y armar» para crear la playlist.");
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, PreviewPlayer) || _previewRequest is not OpenRequest request)
            return;
        PreviewPlayer.Play();
        PreviewPlayer.Pause();
        PreviewPlayer.Position = TimeSpan.FromSeconds(request.InSeconds);
        var pauseLater = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        pauseLater.Tick += (_, _) =>
        {
            pauseLater.Stop();
            PreviewPlayer.Pause();
        };
        pauseLater.Start();
    }

    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e) =>
        SetStatus(e.ErrorException?.Message ?? "No se pudo reproducir la vista previa.");

    private void Preview_MediaEnded(object sender, RoutedEventArgs e)
    {
        PreviewPlayer.Pause();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F1:
                Prepare_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.F2:
                Take_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.F3:
                Stop_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.F5:
                Output_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.D1:
            case Key.NumPad1:
                if (e.OriginalSource is not System.Windows.Controls.TextBox) { SetScene(0); e.Handled = true; }
                break;
            case Key.D2:
            case Key.NumPad2:
                if (e.OriginalSource is not System.Windows.Controls.TextBox) { SetScene(1); e.Handled = true; }
                break;
            case Key.D3:
            case Key.NumPad3:
                if (e.OriginalSource is not System.Windows.Controls.TextBox) { SetScene(2); e.Handled = true; }
                break;
            case Key.D4:
            case Key.NumPad4:
                if (e.OriginalSource is not System.Windows.Controls.TextBox) { SetScene(3); e.Handled = true; }
                break;
            case Key.T:
                if (e.OriginalSource is not System.Windows.Controls.TextBox) { Transition_Click(this, new RoutedEventArgs()); e.Handled = true; }
                break;
        }
    }

    private void SyncNow_Click(object sender, RoutedEventArgs e) => SyncToNow(true);

    private void SyncToNow(bool autoAir)
    {
        if (_items.Count == 0)
            return;
        var now = DateTime.Now;
        var index = -1;
        double elapsed = 0;
        for (var i = 0; i < _items.Count; i++)
        {
            var candidate = _items[i];
            if (candidate.StartsAt is not DateTime start)
                continue;
            var length = candidate.OutSeconds > candidate.InSeconds ? candidate.OutSeconds - candidate.InSeconds : 90 * 60;
            if (start.AddSeconds(length) <= now)
            {
                candidate.Status = ItemStatus.Aired;
                continue;
            }
            index = i;
            elapsed = (now - start).TotalSeconds;
            break;
        }
        if (index < 0)
        {
            SetStatus("La parrilla ya terminó o no tiene horarios guardados.");
            return;
        }
        _engine.Arm(index);
        List.SelectedIndex = index;
        if (autoAir && _engine.OnAirIndex is null)
        {
            Air(finished: false);
            if (elapsed > 2)
                _program?.Seek(_items[index].InSeconds + elapsed);
        }
        var title = _items[index].Title;
        SetStatus(elapsed > 60
            ? $"Sincronizado: {title} en curso ({elapsed / 60d:0} min transcurridos)."
            : $"Sincronizado: siguiente {title}.");
    }

    private void Note(string message)
    {
        var line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
        _asRun.Insert(0, line);
        try
        {
            File.AppendAllText(_logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
        }
        catch (IOException)
        {
        }
    }

    private void MarkPoint(bool isOut)
    {
        var item = List.SelectedItem as PlaylistItem;
        if (item is null && _engine.OnAirIndex is int air && air >= 0 && air < _items.Count)
            item = _items[air];
        if (item is null)
            return;
        var position = ProgramSeconds();
        if (isOut)
            item.OutSeconds = Math.Max(position, item.InSeconds);
        else
            item.InSeconds = position;
        if (ReferenceEquals(List.SelectedItem, item))
        {
            InBox.Text = item.InText;
            OutBox.Text = item.OutText;
        }
        SaveQuiet();
        SetStatus((isOut ? "Salida en " : "Entrada en ") + Timecode.Format(position, Fps));
    }

    private void Nudge(double seconds)
    {
        if (_engine.OnAirIndex is null)
            return;
        var next = Math.Max(0, ProgramSeconds() + seconds);
        _program?.Seek(next);
    }

    private void ShowGraphic(PlaylistItem item)
    {
        RefreshTitles();
    }

    private void TitleAuto_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _session.TitleAuto = TitleAutoBox.IsChecked == true;
        if (!_session.TitleAuto || _engine.OnAirIndex is null)
            HideTitles();
        else
            ArmTitles();
        SaveSession();
    }

    private void TitleTiming_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _session.TitleEverySeconds = ReadEverySeconds();
        _session.TitleHoldSeconds = ReadHoldSeconds();
        SaveSession();
    }

    private int ReadEverySeconds()
    {
        if (!int.TryParse(EveryBox.Text, out var minutes))
            minutes = 3;
        return Math.Clamp(minutes, 1, 60) * 60;
    }

    private int ReadHoldSeconds()
    {
        if (!int.TryParse(HoldBox.Text, out var seconds))
            seconds = 12;
        return Math.Clamp(seconds, 5, 30);
    }

    private bool _sceneBar = true;
    private bool _syncingSources;
    private bool _sceneApplying;
    private static readonly string[] SceneNames = ["Cine", "Rótulo", "Solo logo", "Negro"];
    private List<YouTubeEntry> _ytEntries = [];
    private bool _ytBusy;
    private string? _ytTitle;

    private string? YtBrowser() => YtBrowserBox.SelectedIndex switch
    {
        1 => "chrome",
        2 => "edge",
        3 => "firefox",
        _ => null
    };

    private async void YtLoad_Click(object sender, RoutedEventArgs e)
    {
        if (_ytBusy)
            return;
        var url = YtUrlBox.Text.Trim();
        if (url.Length == 0)
        {
            YtStatus.Text = "Pega un enlace de YouTube (lista o video).";
            return;
        }
        _ytBusy = true;
        YtStatus.Text = "Leyendo la lista con yt-dlp…";
        try
        {
            var (entries, title, error) = await YouTubeSource.ListAsync(url, YtBrowser(), CancellationToken.None);
            if (error is not null)
            {
                YtStatus.Text = error;
                _ytEntries = [];
                YtList.ItemsSource = null;
                return;
            }
            _ytEntries = entries;
            _ytTitle = title;
            if (string.IsNullOrWhiteSpace(YtSeriesBox.Text) && !string.IsNullOrWhiteSpace(title))
                YtSeriesBox.Text = title;
            YtList.ItemsSource = entries;
            YtStatus.Text = entries.Count == 0
                ? "La lista vino vacía."
                : (entries.Count == 1 ? "1 video." : $"{entries.Count} videos.") + " Selecciona los que quieras y pulsa Descargar y agregar.";
        }
        catch (Exception ex)
        {
            YtStatus.Text = "Error: " + ex.Message;
        }
        finally
        {
            _ytBusy = false;
        }
    }

    private void YtAll_Click(object sender, RoutedEventArgs e) => YtList.SelectAll();

    private void YtCache_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(YouTubeSource.CacheFolder);
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + YouTubeSource.CacheFolder + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            YtStatus.Text = ex.Message;
        }
    }

    private async void YtDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_ytBusy)
            return;
        if (_ytEntries.Count == 0 && YtAsSeriesBox.IsChecked != true)
        {
            YtStatus.Text = "Carga una lista primero.";
            return;
        }
        if (YtAsSeriesBox.IsChecked == true)
        {
            await DownloadSeriesAsync();
            return;
        }
        var selected = YtList.SelectedItems.Cast<YouTubeEntry>().ToList();
        if (selected.Count == 0)
            selected = _ytEntries.ToList();
        _ytBusy = true;
        var progress = new Progress<string>(text => YtStatus.Text = text);
        var added = 0;
        try
        {
            for (var i = 0; i < selected.Count; i++)
            {
                var entry = selected[i];
                YtStatus.Text = $"Descargando {i + 1}/{selected.Count}: {entry.Title}";
                var file = YouTubeSource.FindDownloaded(entry.Id);
                if (file is null)
                {
                    var (downloaded, error) = await YouTubeSource.DownloadAsync(
                        "https://www.youtube.com/watch?v=" + entry.Id,
                        entry.Id,
                        YtBrowser(),
                        progress,
                        CancellationToken.None);
                    if (downloaded is null)
                    {
                        YtStatus.Text = $"Error con {entry.Title}: {error}";
                        continue;
                    }
                    file = downloaded;
                }
                AddYouTubeItem(entry, file);
                added++;
            }
            YtStatus.Text = added == 0 ? "No se agregó nada." : added == 1 ? "Se agregó 1 video a la programación." : $"Se agregaron {added} videos a la programación.";
            SaveQuiet();
        }
        catch (Exception ex)
        {
            YtStatus.Text = "Error: " + ex.Message;
        }
        finally
        {
            _ytBusy = false;
        }
    }

    private async Task DownloadSeriesAsync()
    {
        var name = YtSeriesBox.Text.Trim();
        if (name.Length == 0)
            name = string.IsNullOrWhiteSpace(_ytTitle) ? "Serie YouTube" : _ytTitle!;
        name = SafeName(name);
        var root = YtSeriesFolderBox.Text.Trim();
        if (root.Length == 0)
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "series");
        var folder = Path.Combine(root, name);
        _ytBusy = true;
        var progress = new Progress<string>(text => YtStatus.Text = text);
        try
        {
            YtStatus.Text = $"Descargando la serie «{name}»…";
            var (files, error) = await YouTubeSource.DownloadSeriesAsync(
                YtUrlBox.Text.Trim(), folder, YtBrowser(), progress, CancellationToken.None);
            if (files == 0)
            {
                YtStatus.Text = "Error: " + (error ?? "no se descargó ningún episodio.");
                return;
            }
            YtSeriesFolderBox.Text = root;
            SeriesBox.IsChecked = true;
            SaveSession();
            YtStatus.Text = $"Serie «{name}»: {files} episodios en {folder}. Pulsa Escanear y armar.";
        }
        catch (Exception ex)
        {
            YtStatus.Text = "Error: " + ex.Message;
        }
        finally
        {
            _ytBusy = false;
        }
    }

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return clean.Length == 0 ? "Serie" : clean;
    }

    private void AddYouTubeItem(YouTubeEntry entry, string file)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => AddYouTubeItem(entry, file));
            return;
        }
        var item = new PlaylistItem
        {
            Title = entry.Title,
            MediaPath = file,
            Type = "Video",
            Subtitle = "YouTube · " + entry.Id,
            Gender = "YouTube",
            OutSeconds = entry.Seconds,
            FramesPerSecond = Fps,
            Status = ItemStatus.Ready
        };
        var at = _items.Count;
        _engine.Insert(at, item);
        _items.Insert(at, item);
    }

    private bool _previewPlaying;
    private readonly Dictionary<string, (string Tech, string Audio)> _mediaInfoCache = new(StringComparer.OrdinalIgnoreCase);

    private void PreviewPlay_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewPlayer.Source is null)
            return;
        _previewPlaying = !_previewPlaying;
        if (_previewPlaying)
            PreviewPlayer.Play();
        else
            PreviewPlayer.Pause();
        PreviewPlayButton.Content = _previewPlaying ? "PAUSE" : "PLAY";
    }

    private void PreviewStop_Click(object sender, RoutedEventArgs e)
    {
        PreviewPlayer.Stop();
        PreviewPlayer.Source = null;
        _previewPlaying = false;
        PreviewPlayButton.Content = "PLAY";
        PreviewClock.Text = "00:00:00";
    }

    private int TransitionDurationMs => TransitionBox.SelectedIndex switch
    {
        0 => 150,
        1 => 300,
        2 => 600,
        3 => 1000,
        _ => 300
    };

    private void TransitionCut_Click(object sender, RoutedEventArgs e) => Take_Click(sender, e);

    private void TransitionFade_Click(object sender, RoutedEventArgs e) => FadeAndTake();

    private void TransitionAuto_Click(object sender, RoutedEventArgs e) => FadeAndTake();

    private void FadeAndTake()
    {
        var half = TimeSpan.FromMilliseconds(TransitionDurationMs / 2d);
        var fadeIn = new DoubleAnimation(0, 1, half);
        fadeIn.Completed += (_, _) =>
        {
            Take_Click(this, new RoutedEventArgs());
            SceneFade.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, half));
        };
        SceneFade.BeginAnimation(OpacityProperty, fadeIn);
    }

    private void SceneMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem item && int.TryParse(item.Tag as string, out var index))
            SetScene(index);
    }

    private void FuenteMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem item)
            return;
        var on = item.IsChecked;
        switch (item.Tag as string)
        {
            case "video":
                SourceVideo.IsChecked = on;
                break;
            case "logo":
                SourceLogo.IsChecked = on;
                break;
            case "bar":
                SourceBar.IsChecked = on;
                break;
            case "black":
                SourceBlack.IsChecked = on;
                break;
        }
    }

    private void About_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(
            "Playout · Consola de emisión\n\nPreview/Program con VLC, escenas y capas, parrilla automática de películas, series y musicales, tandas, EPG XMLTV, streaming RTMP/UDP/SRT, grabación a TS, YouTube y perfiles de salida.\n\nWindows 10/11 · 64 bits.",
            "Acerca de Playout",
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    private void UpdateFooter()
    {
        ActualText.Text = string.IsNullOrWhiteSpace(ListNameText.Text) ? "" : "Programación: " + ListNameText.Text;
        try
        {
            var root = Path.GetPathRoot(string.IsNullOrWhiteSpace(_session.MovieFolder) ? Environment.CurrentDirectory : _session.MovieFolder);
            if (string.IsNullOrEmpty(root))
                root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(root);
            var used = 100d - drive.AvailableFreeSpace * 100d / drive.TotalSize;
            DiskText.Text = $"Disco {used:0}%";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            try
            {
                var system = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                var used = 100d - system.AvailableFreeSpace * 100d / system.TotalSize;
                DiskText.Text = $"Disco {used:0}% (sistema)";
            }
            catch (Exception fallback) when (fallback is IOException or ArgumentException)
            {
                DiskText.Text = "Disco --";
            }
        }
    }

    private async Task ProbeInfoAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || IsLivePath(path))
        {
            InfoTech.Text = IsLivePath(path) ? "Señal en directo" : "";
            InfoAudio.Text = "";
            return;
        }
        if (_mediaInfoCache.TryGetValue(path, out var cached))
        {
            InfoTech.Text = cached.Tech;
            InfoAudio.Text = cached.Audio;
            return;
        }
        var probe = FindProbe();
        if (probe is null)
        {
            InfoTech.Text = "ffprobe no disponible";
            return;
        }
        InfoTech.Text = "Leyendo datos del medio…";
        var json = await Task.Run(() =>
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo(probe)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                start.ArgumentList.Add("-v");
                start.ArgumentList.Add("error");
                start.ArgumentList.Add("-print_format");
                start.ArgumentList.Add("json");
                start.ArgumentList.Add("-show_streams");
                start.ArgumentList.Add(path);
                using var process = System.Diagnostics.Process.Start(start);
                if (process is null)
                    return "";
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(6000);
                return output;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return "";
            }
        });
        if (string.IsNullOrWhiteSpace(json))
        {
            InfoTech.Text = "";
            return;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            string? video = null;
            string? audio = null;
            foreach (var stream in document.RootElement.GetProperty("streams").EnumerateArray())
            {
                var type = stream.TryGetProperty("codec_type", out var kind) ? kind.GetString() : null;
                if (type == "video" && video is null)
                {
                    var width = stream.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
                    var height = stream.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                    var codec = stream.TryGetProperty("codec_name", out var c) ? c.GetString() : "?";
                    var rate = stream.TryGetProperty("r_frame_rate", out var r) ? r.GetString() ?? "0/1" : "0/1";
                    var fps = 0d;
                    var parts = rate.Split('/');
                    if (parts.Length == 2 && double.TryParse(parts[1], out var denominator) && denominator > 0 && double.TryParse(parts[0], out var numerator))
                        fps = numerator / denominator;
                    video = $"{width}×{height} · {fps:0.##} fps · {codec}";
                }
                else if (type == "audio" && audio is null)
                {
                    var codec = stream.TryGetProperty("codec_name", out var c) ? c.GetString() : "?";
                    var channels = stream.TryGetProperty("channels", out var ch) ? ch.GetInt32() : 0;
                    audio = $"Audio: {codec} · {channels} canales";
                }
            }
            var tech = video ?? "Video: —";
            var audioLine = audio ?? "Audio: —";
            _mediaInfoCache[path] = (tech, audioLine);
            if (List.SelectedItem is PlaylistItem current && current.MediaPath == path)
            {
                InfoTech.Text = tech;
                InfoAudio.Text = audioLine;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            InfoTech.Text = "";
        }
    }

    private void Scene_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _sceneApplying || SceneList.SelectedIndex < 0)
            return;
        ApplyScene(SceneList.SelectedIndex, animate: true);
    }

    private void Transition_Click(object sender, RoutedEventArgs e)
    {
        var index = SceneList.SelectedIndex < 0 ? 1 : SceneList.SelectedIndex;
        ApplyScene(index, animate: true);
    }

    private int TransitionMs() => TransitionBox.SelectedIndex switch
    {
        1 => 300,
        2 => 600,
        3 => 1000,
        _ => 0
    };

    private void SetScene(int index)
    {
        _sceneApplying = true;
        SceneList.SelectedIndex = index;
        _sceneApplying = false;
        ApplyScene(index, animate: true);
    }

    private void ApplyScene(int index, bool animate)
    {
        var milliseconds = TransitionMs();
        if (!animate || milliseconds <= 0)
        {
            ApplySceneNow(index);
            return;
        }
        var half = TimeSpan.FromMilliseconds(milliseconds / 2d);
        var fadeIn = new DoubleAnimation(0, 1, half);
        fadeIn.Completed += (_, _) =>
        {
            ApplySceneNow(index);
            SceneFade.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, half));
        };
        SceneFade.BeginAnimation(OpacityProperty, fadeIn);
    }

    private void ApplySceneNow(int index)
    {
        _sceneBar = index == 1;
        SceneBlack.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        SetSceneLogo(index is 1 or 2);
        if (_sceneBar)
        {
            RefreshTitles();
            LowerThird.Visibility = Visibility.Visible;
            PublishBanner();
        }
        else
        {
            HideTitles();
        }
        _sceneApplying = true;
        SceneList.SelectedIndex = index;
        _sceneApplying = false;
        SetStatus("Escena: " + SceneNames[Math.Clamp(index, 0, SceneNames.Length - 1)]);
    }

    private void SetSceneLogo(bool show)
    {
        if (show)
        {
            if (LogoImage.Source is BitmapSource logo)
            {
                LogoImage.Visibility = Visibility.Visible;
                PublishLogo(logo);
                return;
            }
            if (!string.IsNullOrWhiteSpace(_session.LogoPath) && File.Exists(_session.LogoPath))
            {
                ShowLogo(_session.LogoPath);
                return;
            }
        }
        LogoImage.Visibility = Visibility.Collapsed;
        _rtmp.SetLogo(null, 0, 0);
    }

    private void ArmTitles()
    {
        if (!_sceneBar || !_session.TitleAuto || _engine.OnAirIndex is null)
        {
            HideTitles();
            return;
        }
        RefreshTitles();
        if (HasTemplate())
        {
            ApplyTemplate(false);
            TemplateImage.Visibility = Visibility.Visible;
            LowerThird.Visibility = Visibility.Collapsed;
        }
        else
        {
            TemplateImage.Visibility = Visibility.Collapsed;
            LowerThird.Visibility = Visibility.Visible;
        }
        PublishBanner();
        SyncBarSource(true);
        var now = DateTime.UtcNow;
        var hold = ReadHoldSeconds();
        _titleHideAt = now.AddSeconds(hold);
        _titleShowAt = now.AddSeconds(Math.Max(hold + 5, ReadEverySeconds()));
    }

    private void UpdateTitleCycle()
    {
        if (_inBreak)
            return;
        if (!_session.TitleAuto || _engine.OnAirIndex is null)
            return;
        var now = DateTime.UtcNow;
        if (LowerThird.Visibility == Visibility.Visible && now >= _titleHideAt)
            HideTitles();
        else if (LowerThird.Visibility != Visibility.Visible && now >= _titleShowAt)
            ArmTitles();
    }

    private bool HasTemplate() =>
        !string.IsNullOrWhiteSpace(_session.TitleTemplatePath) && File.Exists(_session.TitleTemplatePath);

    private void HideTitles()
    {
        _titleHideAt = DateTime.MaxValue;
        if (_engine.OnAirIndex is null)
            _titleShowAt = DateTime.MaxValue;
        LowerThird.Visibility = Visibility.Collapsed;
        TemplateImage.Visibility = Visibility.Collapsed;
        _rtmp.SetBanner(null, 0, 0);
        SyncBarSource(false);
    }

    private void RefreshTitles()
    {
        if (_engine.OnAirIndex is int air && air >= 0 && air < _items.Count)
        {
            var item = _items[air];
            OnAirTitle.Text = MovieTitle.OnScreen(item.Title);
            OnAirSubtitle.Text = string.IsNullOrWhiteSpace(item.Subtitle) ? item.Gender : item.Subtitle;
        }
        var nextIndex = _engine.PreviewIndex;
        var showNext = nextIndex is int next && next >= 0 && next < _items.Count && (next != _engine.OnAirIndex || _engine.Loop);
        NextColumn.Visibility = showNext ? Visibility.Visible : Visibility.Collapsed;
        if (showNext && nextIndex is int index)
        {
            var item = _items[index];
            NextTitle.Text = MovieTitle.OnScreen(item.Title);
            NextLine.Text = string.IsNullOrWhiteSpace(item.Subtitle) ? item.Gender : item.Subtitle;
        }
        else
        {
            NextTitle.Text = "";
            NextLine.Text = "";
        }
        ApplyTitleLook();
        if (HasTemplate() && _engine.OnAirIndex is not null)
            ApplyTemplate(false);
        if (LowerThird.Visibility == Visibility.Visible || TemplateImage.Visibility == Visibility.Visible)
            PublishBanner();
    }

    private void PublishBanner()
    {
        try
        {
            PublishBannerCore();
        }
        catch (Exception ex)
        {
            _rtmp.SetBanner(null, 0, 0);
            SetStatus("El título no se pudo dibujar: " + ex.Message);
        }
    }

    private void PublishBannerCore()
    {
        if (HasTemplate())
        {
            var frameWidth = Math.Max(2, _rtmp.FrameWidth);
            var frameHeight = Math.Max(2, _rtmp.FrameHeight);
            var rendered = TitleTemplates.Render(_session.TitleTemplatePath!, OnAirTitle.Text, OnAirSubtitle.Text, frameWidth, frameHeight, out var templateError, TemplateMap());
            if (rendered is null)
            {
                _rtmp.SetBanner(null, 0, 0);
                TemplateStatus.Text = "Plantilla: " + templateError;
                return;
            }
            var templateStride = frameWidth * 4;
            var templatePixels = new byte[templateStride * frameHeight];
            rendered.CopyPixels(templatePixels, templateStride, 0);
            _rtmp.MoveBanner(0, 0);
            _rtmp.SetBanner(templatePixels, frameWidth, frameHeight);
            return;
        }
        if (LowerThird.Visibility != Visibility.Visible || string.IsNullOrWhiteSpace(OnAirTitle.Text))
        {
            _rtmp.SetBanner(null, 0, 0);
            return;
        }
        var template = SelectedTemplate();
        var scale = TitleFactor();
        var box = OutputBox(_session.BarX, _session.BarY, _session.BarW, _session.BarH);
        var width = Math.Clamp(box.Width, 80, _rtmp.FrameWidth);
        var height = Math.Clamp(box.Height, 36, _rtmp.FrameHeight);
        var visual = new DrawingVisual();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var titleSize = Math.Max(18, height * 0.42 * scale);
        var small = Math.Max(12, height * 0.18 * scale);
        var muted = TitleColor(InkHex.Text, Color.FromRgb(0xD0, 0xD6, 0xE4));
        var ink = new SolidColorBrush(TitleColor(InkHex.Text, Colors.White));
        var accent = new SolidColorBrush(TitleColor(AccentHex.Text, Color.FromRgb(0xE5, 0x39, 0x35)));
        var back = TitleColor(BackHex.Text, Color.FromRgb(0x10, 0x18, 0x28));
        back.A = (byte)Math.Clamp(TitleOpacitySlider.Value / 100d * 255d, 0, 255);
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, 0, width, height));
            context.DrawRectangle(accent, null, new Rect(0, 0, 4, height));
            if (template == "Cinta")
            {
                context.DrawText(Line(OnAirTitle.Text, titleSize, ink, dpi, width - 40), new Point(16, height * 0.18));
            }
            else if (template == "Compacta")
            {
                context.DrawText(Line(OnAirTitle.Text, titleSize, ink, dpi, width * 0.46), new Point(16, height * 0.22));
                if (NextColumn.Visibility == Visibility.Visible)
                    context.DrawText(Line("A continuación  " + NextTitle.Text, small + 2, new SolidColorBrush(muted), dpi, width * 0.46), new Point(width * 0.5, height * 0.28));
            }
            else
            {
                context.DrawText(Line("AHORA", small, accent, dpi, width * 0.4), new Point(16, height * 0.06));
                context.DrawText(Line(OnAirTitle.Text, titleSize, ink, dpi, width - 32), new Point(16, height * 0.28));
                context.DrawText(Line(OnAirSubtitle.Text, small, new SolidColorBrush(muted), dpi, width - 32), new Point(16, height * 0.66));
                if (template != "Esquina" && NextColumn.Visibility == Visibility.Visible)
                {
                    context.DrawText(Line("A CONTINUACIÓN", small, accent, dpi, width * 0.4), new Point(width * 0.52, height * 0.06));
                    context.DrawText(Line(NextTitle.Text, titleSize - 2, ink, dpi, width * 0.44), new Point(width * 0.52, height * 0.32));
                }
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        _rtmp.MoveBanner(box.X, box.Y);
        _rtmp.SetBanner(pixels, width, height);
    }

    private void ApplyTitleLook()
    {
        var template = SelectedTemplate();
        var corner = template == "Esquina";
        var tape = template == "Cinta";
        NowKicker.Visibility = tape ? Visibility.Collapsed : Visibility.Visible;
        OnAirSubtitle.Visibility = tape ? Visibility.Collapsed : Visibility.Visible;
        if (tape || corner)
            NextColumn.Visibility = Visibility.Collapsed;
        var ink = new SolidColorBrush(TitleColor(InkHex.Text, Colors.White));
        var accent = new SolidColorBrush(TitleColor(AccentHex.Text, Color.FromRgb(0xE5, 0x39, 0x35)));
        var back = TitleColor(BackHex.Text, Color.FromRgb(0x10, 0x18, 0x28));
        back.A = (byte)Math.Clamp(TitleOpacitySlider.Value / 100d * 255d, 0, 255);
        LowerThird.Background = new SolidColorBrush(back);
        TitleAccentBar.Background = accent;
        NowKicker.Foreground = accent;
        NextKicker.Foreground = accent;
        OnAirTitle.Foreground = ink;
        NextTitle.Foreground = ink;
        OnAirSubtitle.Foreground = ink;
        NextLine.Foreground = ink;
        BackWell.Background = new SolidColorBrush(TitleColor(BackHex.Text, Color.FromRgb(0x10, 0x18, 0x28)));
        InkWell.Background = ink;
        AccentWell.Background = accent;
        OpacityLabel.Text = ((int)Math.Round(TitleOpacitySlider.Value)).ToString() + " %";
        PlaceOverlays();
    }

    private void PlaceOverlays()
    {
        var frameW = ProgramStage.ActualWidth;
        var frameH = ProgramStage.ActualHeight;
        if (frameW < 20 || frameH < 20)
            return;
        Put(LogoImage, frameW, frameH, _session.LogoX, _session.LogoY, _session.LogoW, _session.LogoH);
        Put(LowerThird, frameW, frameH, _session.BarX, _session.BarY, _session.BarW, _session.BarH);
        var scale = TitleFactor();
        var barH = LowerThird.Height;
        NowKicker.FontSize = Math.Max(8, barH * 0.16 * scale);
        NextKicker.FontSize = Math.Max(8, barH * 0.14 * scale);
        OnAirTitle.FontSize = Math.Max(10, barH * 0.42 * scale);
        OnAirSubtitle.FontSize = Math.Max(8, barH * 0.2 * scale);
        NextTitle.FontSize = Math.Max(10, barH * 0.32 * scale);
        NextLine.FontSize = Math.Max(8, barH * 0.18 * scale);
        var logo = OutputBox(_session.LogoX, _session.LogoY, _session.LogoW, _session.LogoH);
        var bar = OutputBox(_session.BarX, _session.BarY, _session.BarW, _session.BarH);
        _rtmp.MoveLogo(logo.X, logo.Y, logo.Width, logo.Height);
        _rtmp.MoveBanner(bar.X, bar.Y);
    }

    private static void Put(FrameworkElement element, double frameW, double frameH, double x, double y, double w, double h)
    {
        x = Math.Clamp(x, 0, 0.94);
        y = Math.Clamp(y, 0, 0.94);
        w = Math.Clamp(w, 0.05, 1 - x);
        h = Math.Clamp(h, 0.04, 1 - y);
        element.HorizontalAlignment = HorizontalAlignment.Left;
        element.VerticalAlignment = VerticalAlignment.Top;
        element.Width = frameW * w;
        element.Height = frameH * h;
        element.Margin = new Thickness(frameW * x, frameH * y, 0, 0);
    }

    private readonly record struct FrameBox(int X, int Y, int Width, int Height);

    private FrameBox OutputBox(double x, double y, double w, double h)
    {
        x = Math.Clamp(x, 0, 0.94);
        y = Math.Clamp(y, 0, 0.94);
        w = Math.Clamp(w, 0.05, 1 - x);
        h = Math.Clamp(h, 0.04, 1 - y);
        return new FrameBox(
            (int)(x * _rtmp.FrameWidth),
            (int)(y * _rtmp.FrameHeight),
            Math.Max(2, (int)(w * _rtmp.FrameWidth)),
            Math.Max(2, (int)(h * _rtmp.FrameHeight)));
    }

    private void Canvas_Click(object sender, RoutedEventArgs e)
    {
        var back = TitleColor(BackHex.Text, Color.FromRgb(0x10, 0x18, 0x28));
        var ink = TitleColor(InkHex.Text, Colors.White);
        var accent = TitleColor(AccentHex.Text, Color.FromRgb(0xE5, 0x39, 0x35));
        try
        {
            var dialog = new OverlayCanvasWindow(_session, LogoImage.Source, OnAirTitle.Text, OnAirSubtitle.Text, back, ink, accent) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;
        }
        catch (Exception ex)
        {
            SetStatus("No se pudo abrir el lienzo: " + ex.Message);
            return;
        }
        PlaceOverlays();
        if (LogoImage.Source is BitmapSource logo)
            PublishLogo(logo);
        if (LowerThird.Visibility == Visibility.Visible)
            PublishBanner();
        SaveSession();
        SetStatus("Lienzo guardado. El logo y la barra quedan en esa posición.");
    }

    private string SelectedTemplate()
    {
        return TemplateBox.SelectedIndex switch
        {
            1 => "Compacta",
            2 => "Esquina",
            3 => "Cinta",
            _ => "Barra"
        };
    }

    private double TitleFactor()
    {
        if (!int.TryParse(TitleScaleBox.Text.Trim(), out var percent))
            percent = _session.TitleScale;
        return Math.Clamp(percent, 40, 140) / 100d;
    }

    private static Color TitleColor(string text, Color fallback) =>
        TitleColorWindow.TryRead(text, out var color) ? color : fallback;

    private static string ShownHex(string text, string fallback) =>
        TitleColorWindow.TryRead(text, out var color) ? TitleColorWindow.ToHex(color) : fallback;

    private void PickBack_Click(object sender, RoutedEventArgs e) => PickColor(BackHex, BackWell);
    private void PickInk_Click(object sender, RoutedEventArgs e) => PickColor(InkHex, InkWell);
    private void PickAccent_Click(object sender, RoutedEventArgs e) => PickColor(AccentHex, AccentWell);

    private void PickColor(TextBox box, Button well)
    {
        var dialog = new TitleColorWindow(ShownHex(box.Text, "#FFFFFF")) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        box.Text = dialog.Hex;
        well.Background = new SolidColorBrush(TitleColor(dialog.Hex, Colors.White));
        ApplyTitleLook();
        if (LowerThird.Visibility == Visibility.Visible)
            PublishBanner();
        SaveSession();
    }

    private void Color_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        ApplyTitleLook();
        if (LowerThird.Visibility == Visibility.Visible)
            PublishBanner();
        SaveSession();
    }

    private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;
        ApplyTitleLook();
        if (LowerThird.Visibility == Visibility.Visible)
            PublishBanner();
        SaveSession();
    }

    private void Template_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _session.TitleTemplate = SelectedTemplate();
        ApplyTitleLook();
        if (LowerThird.Visibility == Visibility.Visible)
            PublishBanner();
        SaveSession();
    }

    private void TitleScale_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        if (!int.TryParse(TitleScaleBox.Text.Trim(), out var percent))
            percent = 60;
        _session.TitleScale = Math.Clamp(percent, 40, 140);
        TitleScaleBox.Text = _session.TitleScale.ToString();
        ApplyTitleLook();
        if (LowerThird.Visibility == Visibility.Visible)
            PublishBanner();
        SaveSession();
    }

    private static FormattedText Line(string text, double size, Brush brush, double dpi, double maxWidth)
    {
        var line = new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, dpi)
        {
            MaxTextWidth = maxWidth,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        return line;
    }

    private void PublishLogo(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        if (width <= 0 || height <= 0 || width > 2400 || height > 2400)
            return;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);
        _rtmp.SetLogo(pixels, width, height);
        var box = OutputBox(_session.LogoX, _session.LogoY, _session.LogoW, _session.LogoH);
        _rtmp.MoveLogo(box.X, box.Y, box.Width, box.Height);
    }

    private void ShowLogo(string path)
    {
        if (!File.Exists(path))
            return;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            LogoImage.Source = image;
            LogoImage.Visibility = Visibility.Visible;
            _session.LogoPath = path;
            PublishLogo(image);
        }
        catch (IOException)
        {
            SetStatus("No se pudo abrir el logo.");
        }
        catch (NotSupportedException)
        {
            SetStatus("Ese archivo no es una imagen que se pueda mostrar.");
        }
    }

    private void RefreshNext()
    {
        if (_engine.PreviewIndex is int index && index >= 0 && index < _items.Count)
            NextText.Text = "Siguiente: —" + _items[index].Title;
        else
            NextText.Text = "Siguiente: —";
        if (LowerThird.Visibility == Visibility.Visible)
            RefreshTitles();
    }

    private double ProgramEnd()
    {
        if (_engine.OnAirIndex is not int index || index < 0 || index >= _engine.Document.Items.Count)
            return 0;
        var item = _engine.Document.Items[index];
        if (item.OutSeconds > item.InSeconds)
            return item.OutSeconds;
        return _program?.DurationSeconds ?? 0;
    }

    private void SaveQuiet()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(SaveQuiet);
            return;
        }
        if (string.IsNullOrWhiteSpace(_playlistPath))
            return;
        try
        {
            _engine.Document.Save(_playlistPath);
        }
        catch (IOException)
        {
        }
    }

    private string ResolveStartupProfile()
    {
        var saved = StreamProfiles.Find(_session.StreamProfile);
        if (saved is null)
            return "HD";
        if (saved.Kbps == _session.StreamVideoKbps || _session.StreamVideoKbps < 800)
            return saved.Key;
        var exact = StreamProfiles.All
            .Where(profile => profile.Kbps == _session.StreamVideoKbps)
            .OrderBy(profile => Math.Abs(profile.Height - saved.Height))
            .FirstOrDefault();
        return exact?.Key ?? saved.Key;
    }

    private bool _applyingOutput;

    private void OutputSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingOutput || !IsLoaded || OutputSizeBox.SelectedItem is not StreamProfile profile)
            return;
        ApplyOutputProfile(profile.Key, announce: true);
    }

    private void ApplyOutputProfile(string profile, bool announce)
    {
        var chosen = StreamProfiles.Find(profile) ?? StreamProfiles.Default;
        _applyingOutput = true;
        OutputSizeBox.SelectedItem = chosen;
        _applyingOutput = false;
        _session.StreamProfile = chosen.Key;
        if (announce)
            _session.StreamVideoKbps = chosen.Kbps;
        if (!_rtmp.IsRunning)
            _rtmp.UseFrame(chosen.Width, chosen.Height);
        if (announce)
        {
            SaveSession();
            var when = _rtmp.IsRunning ? " Detén la transmisión y vuelve a iniciarla." : "";
            SetStatus($"Perfil {chosen.Label}: {chosen.Width}×{chosen.Height}, {chosen.Kbps / 1000d:0.#} Mb/s.{when}");
        }
    }

    private void SaveSession()
    {
        _session.PlaylistPath = _playlistPath;
        _session.Loop = _engine.Loop;
        _session.TitleAuto = TitleAutoBox.IsChecked == true;
        _session.TitleTemplate = SelectedTemplate();
        if (int.TryParse(TitleScaleBox.Text.Trim(), out var titleScale))
            _session.TitleScale = Math.Clamp(titleScale, 40, 140);
        _session.TitleBack = ShownHex(BackHex.Text, "#101828");
        _session.TitleInk = ShownHex(InkHex.Text, "#F4F7FB");
        _session.TitleAccent = ShownHex(AccentHex.Text, "#E53935");
        _session.TitleOpacity = (int)Math.Round(TitleOpacitySlider.Value);
        _session.TitleEverySeconds = ReadEverySeconds();
        _session.TitleHoldSeconds = ReadHoldSeconds();
        _session.Cg = _session.TitleAuto;
        if (OutputSizeBox.SelectedItem is StreamProfile sizeProfile)
            _session.StreamProfile = sizeProfile.Key;
        _session.MovieFolder = MovieFolderBox.Text.Trim();
        _session.MusicFolder = MusicFolderBox.Text.Trim();
        _session.SeriesFolder = SeriesFolderBox.Text.Trim();
        _session.YtSeriesFolder = YtSeriesFolderBox.Text.Trim();
        _session.SeriesOn = SeriesBox.IsChecked == true;
        if (int.TryParse(SeriesPassesBox.Text.Trim(), out var seriesPasses))
            _session.SeriesPasses = Math.Clamp(seriesPasses, 1, 12);
        if (int.TryParse(SeriesEpisodesBox.Text.Trim(), out var seriesEpisodes))
            _session.SeriesEpisodes = Math.Clamp(seriesEpisodes, 1, 12);
        _session.SeriesRepeatInDay = SeriesRepeatBox.IsChecked == true;
        _session.SeriesPassesPerDay = int.TryParse(SerTabPassesBox.Text.Trim(), out var slotPasses) ? Math.Clamp(slotPasses, 1, 12) : 2;
        _session.SeriesEpisodesPerPass = int.TryParse(SerTabEpisodesBox.Text.Trim(), out var slotEpisodes) ? Math.Clamp(slotEpisodes, 1, 12) : 1;
        _session.SeriesRepeatPassesPerDay = int.TryParse(SerTabRepeatPassesBox.Text.Trim(), out var repeatPasses) ? Math.Clamp(repeatPasses, 0, _session.SeriesPassesPerDay) : 1;
        _session.MixMusic = MixMusicBox.IsChecked == true;
        _session.ScheduleDays = SelectedDays();
        if (int.TryParse(MusicHourBox.Text.Trim(), out var musicHour))
            _session.MusicHour = Math.Clamp(musicHour, 0, 23);
        _session.AdultNightOnly = AdultNightBox.IsChecked == true;
        if (int.TryParse(AdultHourBox.Text.Trim(), out var adultHourValue))
            _session.AdultHour = Math.Clamp(adultHourValue, 0, 23);
        try
        {
            _session.Save(_sessionPath);
        }
        catch (IOException)
        {
        }
    }

    private double ProgramSeconds() => _program?.PositionSeconds ?? 0;

    private bool _spotOpen;

    private void ConsiderBreaks()
    {
        var plan = _session.Breaks;
        if (plan.ScheduleEnabled)
        {
            var slot = AdBreakPlanner.DueSlot(DateTime.Now, plan.Times, _session.LastBreakSlot);
            if (slot is not null)
            {
                StartBreak("de horario", plan.ScheduleSpots, plan.ScheduleSeconds, slot);
                return;
            }
        }
        if (!plan.RandomEnabled || !_randomArmed || _paused || _engine.OnAirIndex is null || DateTime.Now < _nextRandom)
            return;
        var end = ProgramEnd();
        var position = ProgramSeconds();
        if (end > position && end - position < 20)
        {
            _nextRandom = DateTime.Now.AddMinutes(AdBreakPlanner.ClampMinutes(plan.EveryMinutes));
            return;
        }
        StartBreak("aleatoria", plan.RandomSpots, plan.RandomSeconds, null);
    }

    private int SelectedDays()
    {
        var index = DaysBox.SelectedIndex;
        return index >= 0 && index < DayLoopPlanner.AllowedDays.Length ? DayLoopPlanner.AllowedDays[index] : 7;
    }

    private void PickMovieFolder_Click(object sender, RoutedEventArgs e) => PickFolder(MovieFolderBox);

    private void PickSeriesFolder_Click(object sender, RoutedEventArgs e) => PickFolder(SeriesFolderBox);

    private void PickSerTabFolder_Click(object sender, RoutedEventArgs e) => PickFolder(SerTabFolderBox);

    private void AddSeriesTab_Click(object sender, RoutedEventArgs e)
    {
        var name = SerTabTitleBox.Text.Trim();
        if (name.Length == 0)
        {
            SerTabStatus.Text = "Escribe el nombre de la serie.";
            return;
        }
        var folder = SerTabFolderBox.Text.Trim();
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            SerTabStatus.Text = "Elige la carpeta de la serie.";
            return;
        }
        if (!TimeSpan.TryParseExact(SerTabHourBox.Text.Trim(), ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var start))
        {
            SerTabStatus.Text = "Hora no válida (usa HH:mm).";
            return;
        }
        var passes = int.TryParse(SerTabPassesBox.Text.Trim(), out var parsedPasses) ? Math.Clamp(parsedPasses, 1, 12) : 2;
        var episodes = int.TryParse(SerTabEpisodesBox.Text.Trim(), out var parsedEpisodes) ? Math.Clamp(parsedEpisodes, 1, 12) : 1;
        var repeatPasses = int.TryParse(SerTabRepeatPassesBox.Text.Trim(), out var parsedRepeat) ? Math.Clamp(parsedRepeat, 0, Math.Max(0, passes - 1)) : Math.Min(1, Math.Max(0, passes - 1));
        var gender = SerTabGenderBox.Text.Trim();

        var existingIndex = _session.SeriesSlots.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var repeatSameEpisode = repeatPasses > 0;
        var slot = new SeriesSlot(name, folder, start, passes, episodes, repeatSameEpisode, repeatPasses);
        if (existingIndex >= 0)
            _session.SeriesSlots[existingIndex] = slot;
        else
            _session.SeriesSlots.Add(slot);
        _session.SeriesPassesPerDay = passes;
        _session.SeriesEpisodesPerPass = episodes;
        _session.SeriesRepeatPassesPerDay = repeatPasses;
        _session.SeriesFolder = folder;
        _session.SeriesOn = true;
        SeriesFolderBox.Text = folder;
        SeriesBox.IsChecked = true;
        SaveSession();
        SerTabStatus.Text = $"Serie «{name}» guardada: {start:hh\\:mm}, {episodes} episodio(s) nuevo(s)/día en {passes} pase(s); {repeatPasses} pase(s) repiten E1.";
        SetStatus("Serie agregada a la programación; usa «Escanear y armar» para incluirla en la playlist.");
        UpdateDaySummary();
    }

    private void UpdateDaySummary()
    {
        if (DaySummary is null)
            return;
        var total = _items.Count;
        var movies = _items.Count(i => i.Type.Contains("Pel", StringComparison.OrdinalIgnoreCase));
        var series = _items.Count(i => i.Type.Contains("Serie", StringComparison.OrdinalIgnoreCase));
        var music = _items.Count(i => i.Type.Contains("Musical", StringComparison.OrdinalIgnoreCase));
        var live = _items.Count(i => i.Type.Contains("Live", StringComparison.OrdinalIgnoreCase));
        var day = _items.FirstOrDefault(i => i.StartsAt is not null)?.StartsAt;
        var label = day is DateTime start ? start.ToString("ddd dd MMM") + " · " : "";
        DaySummary.Text = $"{label}{total} programas · Películas {movies} · Series {series} · Musicales {music} · Live {live}";
    }



    private void PickYtSeriesFolder_Click(object sender, RoutedEventArgs e) => PickFolder(YtSeriesFolderBox);

    private void PickMusicFolder_Click(object sender, RoutedEventArgs e) => PickFolder(MusicFolderBox);

    private void PickFolder(System.Windows.Controls.TextBox box)
    {
        var dialog = new OpenFolderDialog();
        if (!string.IsNullOrWhiteSpace(box.Text) && Directory.Exists(box.Text))
            dialog.InitialDirectory = box.Text;
        if (dialog.ShowDialog(this) == true)
            box.Text = dialog.FolderName;
    }

    private async void BuildSchedule_Click(object sender, RoutedEventArgs e)
    {
        var moviesDir = MovieFolderBox.Text.Trim();
        var musicDir = MusicFolderBox.Text.Trim();
        var configuredSeries = _session.SeriesSlots
            .Where(slot => !string.IsNullOrWhiteSpace(slot.Root))
            .Select(slot => slot.Root.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!Directory.Exists(moviesDir) && !Directory.Exists(musicDir) &&
            !Directory.Exists(SeriesFolderBox.Text.Trim()) &&
            !Directory.Exists(YtSeriesFolderBox.Text.Trim()) &&
            !configuredSeries.Any(Directory.Exists))
        {
            SetStatus("Elige la carpeta de películas o la de videos musicales.");
            return;
        }
        var days = SelectedDays();
        var hour = int.TryParse(MusicHourBox.Text.Trim(), out var parsed) ? Math.Clamp(parsed, 0, 23) : 20;
        MusicHourBox.Text = hour.ToString();
        var adultNight = AdultNightBox.IsChecked == true;
        var adultHour = int.TryParse(AdultHourBox.Text.Trim(), out var parsedAdult) ? Math.Clamp(parsedAdult, 0, 23) : 22;
        AdultHourBox.Text = adultHour.ToString();
        SaveSession();
        SetStatus("Escaneando carpetas…");
        IReadOnlyList<ScheduleSlot> slots;
        HashSet<string> adultPaths;
        Dictionary<string, MovieTag> tags;
        try
        {
            var probe = FindProbe();
            var progress = new Progress<string>(message => SetStatus(message));
            var force = RescanBox.IsChecked == true;
            var movies = (await Task.Run(() => ScanClips(moviesDir, probe, progress, force)))
                .OrderBy(clip => clip.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var music = await Task.Run(() => ScanClips(musicDir, probe, progress, force));
            var seriesRuns = new List<SeriesRun>();
            var seriesCandidates = new List<(string Root, ScheduleClip Clip)>();
            var seriesRoots = new List<string>();
            if (_session.SeriesSlots.Count > 0 || Directory.Exists(SeriesFolderBox.Text.Trim()) || Directory.Exists(YtSeriesFolderBox.Text.Trim()))
            {
                SeriesBox.IsChecked = true;
                _session.SeriesOn = true;
            }
            if (SeriesBox.IsChecked == true)
            {
                foreach (var root in new[] { SeriesFolderBox.Text.Trim(), YtSeriesFolderBox.Text.Trim() }.Concat(configuredSeries))
                {
                    if (root.Length > 0 && Directory.Exists(root) && !seriesRoots.Contains(root, StringComparer.OrdinalIgnoreCase))
                        seriesRoots.Add(root);
                }
                foreach (var root in seriesRoots)
                {
                    var episodes = await Task.Run(() => ScanClips(root, probe, progress, force));
                    seriesCandidates.AddRange(episodes.Select(clip => (root, clip)));
                }
            }
            seriesRuns = seriesCandidates
                .GroupBy(entry => entry.Root + "|" + SeriesKey(entry.Root, entry.Clip.Path), StringComparer.OrdinalIgnoreCase)
                .Select(group => new SeriesRun(
                    SeriesKey(group.First().Root, group.First().Clip.Path),
                    group.Select(entry => entry.Clip).OrderBy(clip => clip.Path, StringComparer.OrdinalIgnoreCase).ToList(),
                    group.First().Root))
                .OrderBy(run => run.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var seriesPasses = Math.Clamp(_session.SeriesPassesPerDay, 1, 12);
            var seriesEpisodes = Math.Clamp(_session.SeriesEpisodesPerPass, 1, 12);
            if (movies.Count == 0 && music.Count == 0 && seriesRuns.Count == 0)
            {
                SetStatus("Esas carpetas no tienen videos.");
                return;
            }
            tags = await ReadTagsAsync(movies);
            adultPaths = movies
                .Where(clip => tags.TryGetValue(clip.Path, out var tag) ? tag.Adult : MovieCatalog.LooksAdult(clip.Path))
                .Select(clip => clip.Path)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var chart = WeekChart();
            var orderedMusic = DayLoopPlanner.OrderByChart(music, chart).ToList();
            var restricted = adultNight && adultPaths.Count > 0;
            var seriesRepeat = SeriesRepeatBox.IsChecked == true;
            var mixMusic = MixMusicBox.IsChecked == true;
            var configuredSlots = seriesRuns.Select(run =>
            {
                var savedSlot = _session.SeriesSlots.FirstOrDefault(slot =>
                    slot.Name.Equals(run.Name, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(slot.Root) && string.Equals(
                        slot.Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        run.Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)));
                var passCount = Math.Clamp(savedSlot?.PassesPerDay ?? seriesPasses, 1, 12);
                var episodeCount = Math.Clamp(savedSlot?.EpisodesPerPass ?? seriesEpisodes, 1, 12);
                var repeatCount = Math.Clamp(savedSlot?.RepeatPassesPerDay ?? _session.SeriesRepeatPassesPerDay, 0, passCount);
                var start = savedSlot?.Start ?? TimeSpan.FromHours(int.TryParse(MusicHourBox.Text.Trim(), out var startHour) ? Math.Clamp(startHour, 0, 23) : 20);
                return new SeriesSlot(run.Name, run.Root, start, passCount, episodeCount,
                    savedSlot?.RepeatSameDay ?? repeatCount > 0, repeatCount);
            }).ToList();
            var cursors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in _session.SeriesCursors)
                cursors[pair.Key] = pair.Value;
            var origin = DayLoopPlanner.NextOrigin(DateTime.Now);
            var planningDays = days;
            slots = await Task.Run(() => DayLoopPlanner.Build(
                movies,
                orderedMusic,
                origin,
                days,
                hour,
                60,
                restricted ? adultPaths : null,
                adultHour,
                seriesRuns.Count > 0 ? seriesRuns : null,
                seriesPasses,
                seriesEpisodes,
                seriesRepeat,
                mixMusic,
                cursors,
                configuredSlots));
            _session.SeriesCursors = new Dictionary<string, int>(cursors, StringComparer.OrdinalIgnoreCase);
            SaveSession();
        }
        catch (Exception ex)
        {
            LogError("Escanear y armar", ex);
            SetStatus(ex.Message);
            return;
        }
        if (slots.Count == 0)
        {
            SetStatus("No se pudo armar la parrilla con esas carpetas.");
            return;
        }
        StopPlayers(finished: false);
        var document = new PlaylistDocument
        {
            Name = "Programación " + days + " días",
            FramesPerSecond = Fps
        };
        foreach (var slot in slots)
        {
            tags.TryGetValue(slot.Path, out var tag);
            var fromName = MovieTitle.FromFileName(slot.Path);
            var isMovie = slot.Kind == "Película";
            var episodeTitle = slot.Kind == "Serie"
                ? $"{slot.SeriesName} · E{slot.EpisodeNumber:00} · {slot.EpisodeTitle}"
                : fromName.Title;
            document.Items.Add(new PlaylistItem
            {
                Title = slot.Kind == "Serie" ? episodeTitle : isMovie && tag is not null ? tag.Title : fromName.Title,
                MediaPath = slot.Path,
                Gender = isMovie && tag is not null && tag.Genre.Length > 0 ? tag.Genre : slot.Kind,
                Type = slot.Kind,
                Subtitle = slot.Kind == "Serie" ? slot.EpisodeTitle : isMovie && tag is not null ? tag.Notice : slot.Line,
                Slot = DayLoopPlanner.ClockLabel(slot.Starts),
                StartsAt = slot.Starts,
                InSeconds = slot.InSeconds,
                OutSeconds = slot.OutSeconds,
                FramesPerSecond = Fps,
                Status = MediaExists(slot.Path) ? ItemStatus.Ready : ItemStatus.Absent
            });
        }
        _engine.Replace(document);
        _engine.Loop = true;
        LoopBox.IsChecked = true;
        BindDocument();
        if (!string.IsNullOrWhiteSpace(_playlistPath))
            SaveQuiet();
        var movieSlots = slots.Count(slot => slot.Kind == "Película");
        var seriesSlotsCount = slots.Count(slot => slot.Kind == "Serie");
        var musicSlotsCount = slots.Count(slot => slot.Kind == "Musical");
        var clips = slots.Count - movieSlots;
        var late = slots.Count(slot => slot.Kind == "Película" && adultPaths.Contains(slot.Path));
        var rule = adultNight
            ? (late > 0 ? $"{late} solo de noche (desde las {adultHour:00}:00)." : "Sin contenido para mayores en esta lista.")
            : "Sin restricción horaria.";
        SetStatus($"Lista de {days} días: {movieSlots} películas, {seriesSlotsCount} episodios de series y {musicSlotsCount} musicales. {rule} Lo más pegado entra a las {hour:00}:00.");
    }

    private async Task<Dictionary<string, MovieTag>> ReadTagsAsync(IReadOnlyList<ScheduleClip> movies)
    {
        var tags = new Dictionary<string, MovieTag>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<ScheduleClip>();
        foreach (var clip in movies)
        {
            if (_catalog.TryGet(clip.Path, out var cached))
                tags[clip.Path] = cached;
            else
                pending.Add(clip);
        }
        var key = (_session.TmdbApiKey ?? "").Trim();
        if (key.Length == 0 || pending.Count == 0)
            return tags;

        SetStatus($"Buscando título, género y clasificación en TMDB… 0/{pending.Count}");
        var gate = new SemaphoreSlim(4);
        var found = new List<(string Path, MovieTag Tag)>();
        var gate2 = new object();
        var done = 0;
        var tasks = pending.Select(async clip =>
        {
            await gate.WaitAsync();
            try
            {
                var data = await _tmdb.LookupAsync(clip.Path, key, CancellationToken.None);
                var fromName = MovieTitle.FromFileName(clip.Path);
                var tag = data is null
                    ? new MovieTag(fromName.Title, fromName.Year, "", "", MovieCatalog.LooksAdult(clip.Path))
                    : new MovieTag(data.Title, data.Year, data.Genre, data.Certification, MovieCatalog.Classify(data, clip.Path));
                lock (gate2)
                {
                    found.Add((clip.Path, tag));
                    done++;
                }
                if (done % 5 == 0 || done == pending.Count)
                    await Dispatcher.InvokeAsync(() => SetStatus($"Buscando título, género y clasificación… {done}/{pending.Count}"));
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
            {
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);
        foreach (var row in found)
        {
            tags[row.Path] = row.Tag;
            _catalog.Put(row.Path, row.Tag);
        }
        _catalog.Save();
        return tags;
    }

    private List<ScheduleClip> ScanClips(string folder, string? probe, IProgress<string>? progress, bool force)
    {
        var found = new List<ScheduleClip>();
        if (!Directory.Exists(folder))
            return found;

        var items = force ? null : _inventory.Get(folder);
        if (items is null)
        {
            items = EnumerateVideos(folder, progress);
            _inventory.Put(folder, items);
        }
        else
        {
            progress?.Report($"Índice guardado de {Path.GetFileName(folder)}: {items.Count} videos (marca «Reescanear» para actualizarlo)");
        }

        var pending = new List<(string Path, long Length)>();
        foreach (var item in items)
        {
            if (_media.TryGet(item.Path, item.Length, out var cached) && cached > 1)
                found.Add(new ScheduleClip(item.Path, cached));
            else
                pending.Add(item);
        }

        if (pending.Count == 0)
        {
            _media.Save();
            return found;
        }

        if (probe is null)
        {
            foreach (var item in pending)
                found.Add(new ScheduleClip(item.Path, 0));
            _media.Save();
            return found;
        }

        var gate = new SemaphoreSlim(4);
        var sync = new object();
        var done = 0;
        var tasks = pending.Select(item => Task.Run(async () =>
        {
            await gate.WaitAsync();
            try
            {
                var seconds = ProbeSeconds(probe, item.Path);
                lock (sync)
                {
                    _media.Put(item.Path, item.Length, seconds);
                    found.Add(new ScheduleClip(item.Path, seconds));
                    done++;
                }
                if (done % 10 == 0 || done == pending.Count)
                    progress?.Report($"Analizando duración… {done}/{pending.Count}");
            }
            finally
            {
                gate.Release();
            }
        })).ToArray();
        try
        {
            Task.WaitAll(tasks);
        }
        catch (AggregateException)
        {
        }
        _media.Save();
        return found;
    }

    private static string SeriesKey(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        var parts = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1)
            return Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return parts[0];
    }

    private static List<(string Path, long Length)> EnumerateVideos(string folder, IProgress<string>? progress)
    {
        var items = new List<(string Path, long Length)>();
        string[] extensions = [".mkv", ".mp4", ".mov", ".avi", ".wmv", ".m4v", ".mpg", ".mpeg", ".ts", ".webm"];
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return items;
        }

        var started = DateTime.UtcNow;
        var seen = 0;
        try
        {
            foreach (var file in files)
            {
                if (items.Count >= 2000)
                    break;
                if (!extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    continue;
                seen++;
                long length = 0;
                try
                {
                    length = new FileInfo(file).Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
                items.Add((file, length));
                if (seen % 25 == 0)
                    progress?.Report($"Escaneando {Path.GetFileName(folder)}… {seen} archivos, {items.Count} videos ({(int)(DateTime.UtcNow - started).TotalSeconds} s)");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        progress?.Report($"{Path.GetFileName(folder)}: {items.Count} videos en {(int)(DateTime.UtcNow - started).TotalSeconds} s.");
        return items;
    }

    private static string? FindProbe()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "ffprobe.exe");
        if (File.Exists(local))
            return local;
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
            return null;
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffprobe.exe");
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static double ProbeSeconds(string probe, string file)
    {
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(probe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardInput = true
            };
            start.ArgumentList.Add("-v");
            start.ArgumentList.Add("error");
            start.ArgumentList.Add("-probesize");
            start.ArgumentList.Add("5000000");
            start.ArgumentList.Add("-analyzeduration");
            start.ArgumentList.Add("2000000");
            start.ArgumentList.Add("-show_entries");
            start.ArgumentList.Add("format=duration");
            start.ArgumentList.Add("-of");
            start.ArgumentList.Add("csv=p=0");
            start.ArgumentList.Add(file);
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null)
                return 0;
            if (!process.WaitForExit(6000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
                return 0;
            }
            var text = process.StandardOutput.ReadToEnd().Trim();
            return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > 1
                ? seconds
                : 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return 0;
        }
    }

    private static IReadOnlyList<string> WeekChart()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Playout");
            var json = http.GetStringAsync("https://rss.applemarketingtools.com/api/v2/es/music/most-played/25/songs.json").GetAwaiter().GetResult();
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("feed", out var feed) || !feed.TryGetProperty("results", out var results))
                return [];
            var titles = new List<string>();
            foreach (var row in results.EnumerateArray())
            {
                var name = row.TryGetProperty("name", out var title) ? title.GetString() : null;
                var artist = row.TryGetProperty("artistName", out var by) ? by.GetString() : null;
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                titles.Add(string.IsNullOrWhiteSpace(artist) ? name : name + " " + artist);
                if (titles.Count >= 25)
                    break;
            }
            return titles;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private void Breaks_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new BreaksWindow(_session.Breaks) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        if (!_session.Breaks.RandomEnabled)
        {
            _randomArmed = false;
            _nextRandom = DateTime.MaxValue;
        }
        else if (_engine.OnAirIndex is not null && !_randomArmed)
        {
            _nextRandom = DateTime.Now.AddMinutes(AdBreakPlanner.ClampMinutes(_session.Breaks.EveryMinutes));
            _randomArmed = true;
        }
        SaveSession();
        UpdateBreakLabel();
        SetStatus("Tandas guardadas.");
    }

    private void BreakNow_Click(object sender, RoutedEventArgs e)
    {
        if (_inBreak)
            return;
        var plan = _session.Breaks;
        StartBreak("manual", plan.RandomSpots, plan.RandomSeconds, null);
    }

    private void StartBreak(string kind, int count, int maxSeconds, string? slotKey)
    {
        if (_inBreak || _advancing)
            return;
        if (slotKey is not null)
            _session.LastBreakSlot = slotKey;
        var pod = AdBreakPlanner.BuildPod(_session.Breaks.Spots, count, maxSeconds, _breakRandom, _adBag)
            .Where(spot => File.Exists(spot.Path))
            .ToList();
        if (pod.Count == 0)
        {
            _nextRandom = DateTime.Now.AddMinutes(AdBreakPlanner.ClampMinutes(_session.Breaks.EveryMinutes));
            SaveSession();
            SetStatus("La tanda no tiene anuncios en disco.");
            return;
        }
        if (_engine.OnAirIndex is int air && air >= 0 && air < _items.Count && MediaExists(_items[air].MediaPath))
        {
            _resumeIndex = air;
            _resumePath = _items[air].MediaPath;
            _resumeSubtitle = _items[air].SubtitlePath;
            _resumeSeconds = Math.Max(0, ProgramSeconds());
        }
        else
        {
            _resumeIndex = null;
            _resumePath = null;
            _resumeSubtitle = null;
        }
        _pod = pod;
        _podIndex = 0;
        _inBreak = true;
        _paused = false;
        _heldAtOut = false;
        _nextRandom = DateTime.Now.AddMinutes(AdBreakPlanner.ClampMinutes(_session.Breaks.EveryMinutes));
        _randomArmed = _session.Breaks.RandomEnabled || _randomArmed;
        Note("Tanda " + kind);
        while (_podIndex < _pod.Count && !PlaySpot())
            _podIndex++;
        if (_podIndex >= _pod.Count)
            FinishBreak();
        SaveSession();
    }

    private bool PlaySpot()
    {
        if (_podIndex < 0 || _podIndex >= _pod.Count || _program is null)
            return false;
        var spot = _pod[_podIndex];
        _spotDuration = spot.Seconds;
        _spotOpen = false;
        _waitForOpen = true;
        AirBadge.Text = "TANDA";
        AirPill.Background = new SolidColorBrush(Color.FromRgb(0x3D, 0x7E, 0xAE));
        AirBadge.Foreground = new SolidColorBrush(Colors.White);
        OnAirTitle.Text = MovieTitle.OnScreen(spot.Title);
        OnAirSubtitle.Text = "PUBLICIDAD";
        NextColumn.Visibility = Visibility.Visible;
        if (_podIndex + 1 < _pod.Count)
        {
            NextTitle.Text = MovieTitle.OnScreen(_pod[_podIndex + 1].Title);
            NextLine.Text = "Siguiente anuncio";
        }
        else
        {
            NextTitle.Text = _resumeIndex is int row && row >= 0 && row < _items.Count ? MovieTitle.OnScreen(_items[row].Title) : "Fin de tanda";
            NextLine.Text = "Vuelve el programa";
        }
        LowerThird.Visibility = Visibility.Visible;
        ApplyTitleLook();
        PublishBanner();
        _program.SetVolume(_session.Volume);
        try
        {
            _program.Play(spot.Path, 0, null);
        }
        catch (Exception ex)
        {
            _waitForOpen = false;
            SetStatus(ex.Message);
            return false;
        }
        SetStatus("Tanda: " + spot.Title);
        UpdateBreakLabel();
        return true;
    }

    private void AdvancePod()
    {
        if (_advancing)
            return;
        _advancing = true;
        try
        {
            _podIndex++;
            while (_podIndex < _pod.Count && !PlaySpot())
                _podIndex++;
            if (_podIndex >= _pod.Count)
                FinishBreak();
        }
        finally
        {
            _advancing = false;
        }
    }

    private void FinishBreak()
    {
        var path = _resumePath;
        var seconds = _resumeSeconds;
        var subtitle = _resumeSubtitle;
        var index = _resumeIndex;
        ClearBreak();
        if (path is not null && index is int row && row >= 0 && row < _items.Count && MediaExists(path) && _program is not null)
        {
            _paused = false;
            _heldAtOut = false;
            AirBadge.Text = "AL AIRE";
            AirPill.Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x23, 0x30));
            AirBadge.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20));
            ShowGraphic(_items[row]);
            ArmTitles();
            PlayProgram(new Cue(row, path, seconds, _items[row].OutSeconds), subtitle);
            List.SelectedIndex = row;
            Note("Fin de tanda");
            SetStatus("El programa continúa.");
            UpdateBreakLabel();
            return;
        }
        if (_engine.OnAirIndex is not null)
            StopPlayers(finished: false);
        else
        {
            AirBadge.Text = "DETENIDO";
            AirPill.Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x23, 0x30));
            AirBadge.Foreground = new SolidColorBrush(Color.FromRgb(0x8D, 0x9A, 0xAE));
            HideTitles();
            SetStatus("Tanda terminada.");
        }
        UpdateBreakLabel();
    }

    private void ClearBreak()
    {
        _inBreak = false;
        _spotOpen = false;
        _pod = [];
        _podIndex = -1;
        _spotDuration = 0;
        _resumePath = null;
        _resumeSubtitle = null;
        _resumeIndex = null;
    }

    private void UpdateBreakLabel()
    {
        if (_inBreak)
        {
            BreakText.Text = "Al aire";
            return;
        }
        var plan = _session.Breaks;
        var parts = new List<string>();
        if (plan.ScheduleEnabled)
        {
            var next = AdBreakPlanner.NextClock(DateTime.Now, plan.Times);
            if (next.Length > 0)
                parts.Add(next);
        }
        if (plan.RandomEnabled && _randomArmed && _nextRandom < DateTime.MaxValue)
        {
            var left = _nextRandom - DateTime.Now;
            if (left < TimeSpan.Zero)
                left = TimeSpan.Zero;
            parts.Add("aleatoria " + Math.Ceiling(left.TotalMinutes).ToString("0") + " min");
        }
        BreakText.Text = parts.Count == 0 ? "Sin tanda" : string.Join(" · ", parts);
    }

    private static void LogError(string context, Exception ex)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout");
            Directory.CreateDirectory(folder);
            File.AppendAllText(
                Path.Combine(folder, "errores.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {context}: {ex}{Environment.NewLine}");
        }
        catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void SyncBarSource(bool visible)
    {
        if (SourceBar is null || SourceBar.IsChecked == visible)
            return;
        _syncingSources = true;
        SourceBar.IsChecked = visible;
        _syncingSources = false;
    }

    private int _nextTick;

    private static bool IsLivePath(string path) => path.Contains("://", StringComparison.Ordinal);

    private bool _liveActive;
    private LiveEvent? _liveEvent;

    private int AddLiveItem(string title, string url, DateTime? startsAt)
    {
        var item = new PlaylistItem
        {
            Title = title,
            MediaPath = url,
            Type = "Live",
            Gender = "Live",
            Subtitle = "EN VIVO",
            FramesPerSecond = Fps,
            Status = ItemStatus.Ready,
            StartsAt = startsAt
        };
        var at = _items.Count;
        _engine.Insert(at, item);
        _items.Insert(at, item);
        SaveQuiet();
        return at;
    }

    private void AddLive_Click(object sender, RoutedEventArgs e)
    {
        var url = LiveUrlBox.Text.Trim();
        if (url.Length == 0)
        {
            SetStatus("Escribe la URL del directo (m3u8, rtmp, ts, srt, udp o YouTube).");
            return;
        }
        var title = string.IsNullOrWhiteSpace(LiveNameBox.Text) ? url : LiveNameBox.Text.Trim();
        AddLiveItem(title, url, null);
        SetStatus("Directo agregado a la lista: " + title);
    }

    private async void LiveNow_Click(object sender, RoutedEventArgs e)
    {
        var raw = LiveUrlBox.Text.Trim();
        if (raw.Length == 0)
        {
            SetStatus("Escribe la URL del directo.");
            return;
        }
        var title = string.IsNullOrWhiteSpace(LiveNameBox.Text) ? "EN VIVO" : LiveNameBox.Text.Trim();
        var url = await ResolveLiveUrlAsync(raw, title);
        var index = AddLiveItem(title, url, DateTime.Now);
        List.SelectedIndex = index;
        Prepare_Click(this, new RoutedEventArgs());
        Air(finished: false);
        SetStatus("Directo al aire: " + title);
    }

    private void ScheduleLive_Click(object sender, RoutedEventArgs e)
    {
        var raw = LiveUrlBox.Text.Trim();
        if (raw.Length == 0)
        {
            SetStatus("Escribe la URL del directo.");
            return;
        }
        var minutes = int.TryParse(LiveMinutesBox.Text.Trim(), out var parsed) ? Math.Clamp(parsed, 1, 1440) : 60;
        var start = DateTime.Now;
        var timeText = LiveHourBox.Text.Trim();
        if (timeText.Length > 0)
        {
            string[] formats = ["H:mm", "HH:mm"];
            if (DateTime.TryParseExact(timeText, formats, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var parsedTime))
            {
                start = DateTime.Today.Add(parsedTime.TimeOfDay);
                if (start < DateTime.Now)
                    start = start.AddDays(1);
            }
            else
            {
                SetStatus("Hora no válida. Usa HH:mm, por ejemplo 21:30.");
                return;
            }
        }
        var title = string.IsNullOrWhiteSpace(LiveNameBox.Text) ? "EN VIVO" : LiveNameBox.Text.Trim();
        _session.LiveEvents.Add(new LiveEvent { Name = title, Url = raw, Start = start, Minutes = minutes });
        SaveSession();
        RefreshLiveList();
        SetStatus($"Evento programado: {title} a las {start:HH:mm} ({minutes} min).");
    }

    private void RemoveLiveEvent_Click(object sender, RoutedEventArgs e)
    {
        var index = LiveEventsList.SelectedIndex;
        if (index < 0 || index >= _session.LiveEvents.Count)
        {
            SetStatus("Selecciona un evento programado.");
            return;
        }
        _session.LiveEvents.RemoveAt(index);
        SaveSession();
        RefreshLiveList();
        SetStatus("Evento eliminado.");
    }

    private void RefreshLiveList()
    {
        LiveEventsList.ItemsSource = null;
        LiveEventsList.ItemsSource = _session.LiveEvents
            .OrderBy(entry => entry.Start)
            .Select(entry => entry.Label)
            .ToList();
    }

    private async Task<string> ResolveLiveUrlAsync(string url, string title)
    {
        var isYoutube = url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase)
                        || url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
        if (!isYoutube)
            return url;
        var tool = YouTubeSource.FindTool();
        if (tool is null)
        {
            SetStatus("Falta yt-dlp para YouTube; se usará la URL tal cual.");
            return url;
        }
        SetStatus("Resolviendo enlace de YouTube…");
        var resolved = await Task.Run(() =>
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo(tool)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                foreach (var argument in new[]
                {
                    "-g", "-f", "bv*[height<=1080]+ba/b[height<=1080]/b",
                    "--no-warnings", "--no-playlist", url
                })
                {
                    start.ArgumentList.Add(argument);
                }
                using var process = System.Diagnostics.Process.Start(start);
                if (process is null)
                    return "";
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(20000);
                return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return "";
            }
        });
        if (string.IsNullOrWhiteSpace(resolved))
        {
            SetStatus("No se pudo resolver YouTube; se usa la URL original.");
            return url;
        }
        return resolved;
    }

    private async void StartLiveEvent(LiveEvent entry)
    {
        var url = await ResolveLiveUrlAsync(entry.Url, entry.Name);
        var index = AddLiveItem(entry.Name, url, entry.Start);
        List.SelectedIndex = index;
        Prepare_Click(this, new RoutedEventArgs());
        Air(finished: false);
        SetStatus("Evento en vivo al aire: " + entry.Name);
    }

    private void CheckLiveEvents()
    {
        var now = DateTime.Now;
        if (_liveActive && _liveEvent is not null && now >= _liveEvent.Start.AddMinutes(_liveEvent.Minutes))
        {
            _liveActive = false;
            _liveEvent = null;
            SetStatus("Evento en vivo finalizado; continúa la programación.");
            if (_engine.OnAirIndex is not null)
                Air(finished: true);
            return;
        }
        if (_liveActive)
            return;
        var next = _session.LiveEvents
            .Where(entry => now >= entry.Start && now < entry.Start.AddMinutes(entry.Minutes))
            .OrderBy(entry => entry.Start)
            .FirstOrDefault();
        if (next is null)
            return;
        _liveActive = true;
        _liveEvent = next;
        StartLiveEvent(next);
    }

    private void LoadTemplate_Click(object sender, RoutedEventArgs e)
    {
        var kind = (sender as FrameworkElement)?.Tag as string ?? "vmix";
        var dialog = new OpenFileDialog
        {
            Title = kind == "obs" ? "Escena de OBS Studio" : "Plantilla de vMix",
            Filter = kind == "obs"
                ? "Escena OBS|*.json"
                : "Plantilla vMix|*.xaml;*.gtzip;*.zip|XAML|*.xaml|Paquete vMix|*.gtzip"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        _session.TitleTemplatePath = dialog.FileName;
        _session.TitleTemplateKind = kind;
        ApplyTemplate(true);
        RefreshFieldsPanel();
        if (_engine.OnAirIndex is not null)
            PublishBanner();
    }

    private void ClearTemplate_Click(object sender, RoutedEventArgs e)
    {
        _session.TitleTemplatePath = null;
        _session.TitleTemplateKind = null;
        TemplateImage.Source = null;
        TemplateImage.Visibility = Visibility.Collapsed;
        TemplatePreview.Source = null;
        TemplateStatus.Text = "Sin plantilla: se usa la barra de la aplicación.";
        RefreshFieldsPanel();
        SaveSession();
        PublishBanner();
        SetStatus("Plantilla de rótulo desactivada.");
    }

    private IReadOnlyDictionary<string, string>? TemplateMap()
    {
        var path = _session.TitleTemplatePath;
        if (string.IsNullOrWhiteSpace(path))
            return null;
        return _session.TitleFieldMaps.TryGetValue(path, out var map) ? map : null;
    }

    private bool _editingFields;

    private void EditTemplateFields_Click(object sender, RoutedEventArgs e)
    {
        if (_editingFields)
            return;
        _editingFields = true;
        try
        {
        var path = _session.TitleTemplatePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetStatus("Primero elige una plantilla vMix u OBS.");
            return;
        }
        var fields = TitleTemplates.Fields(path);
        if (fields.Count == 0)
        {
            SetStatus("Esta plantilla no expone textos con nombre; se usan los dos primeros.");
            return;
        }
        var window = new TitleFieldsWindow(Path.GetFileName(path), fields, TemplateMap()) { Owner = this };
        if (window.ShowDialog() == true && window.Result is not null)
        {
            _session.TitleFieldMaps ??= [];
            _session.TitleFieldMaps[path] = window.Result;
            SaveSession();
            ApplyTemplate(false);
            if (_engine.OnAirIndex is not null)
                PublishBanner();
            SetStatus("Campos de la plantilla actualizados.");
        }
        }
        catch (Exception ex)
        {
            SetStatus("No se pudieron editar los campos: " + ex.Message);
        }
        finally
        {
            _editingFields = false;
        }
    }

    private void ApplyTemplate(bool announce)
    {
        var path = _session.TitleTemplatePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            if (announce)
                TemplateStatus.Text = "No existe la plantilla elegida.";
            return;
        }
        var title = string.IsNullOrWhiteSpace(OnAirTitle.Text) ? TitleBox.Text : OnAirTitle.Text;
        var line = string.IsNullOrWhiteSpace(OnAirSubtitle.Text) ? SubtitleBox.Text : OnAirSubtitle.Text;
        var bitmap = TitleTemplates.Render(path, title, line, TitleTemplates.CanvasWidth, TitleTemplates.CanvasHeight, out var error, TemplateMap());
        if (bitmap is null)
        {
            TemplateStatus.Text = "Plantilla: " + error;
            return;
        }
        TemplatePreview.Source = bitmap;
        TemplateImage.Source = bitmap;
        TemplateStatus.Text = "Plantilla: " + Path.GetFileName(path);
        if (announce)
        {
            SaveSession();
            SetStatus("Plantilla aplicada: " + Path.GetFileName(path));
        }
    }

    private readonly Dictionary<string, System.Windows.Controls.ComboBox> _fieldModes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, System.Windows.Controls.TextBox> _fieldTexts = new(StringComparer.OrdinalIgnoreCase);

    private void RefreshFieldsPanel()
    {
        TitleFieldsPanel.Children.Clear();
        _fieldModes.Clear();
        _fieldTexts.Clear();
        var path = _session.TitleTemplatePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        var fields = TitleTemplates.Fields(path);
        if (fields.Count == 0)
        {
            TitleFieldsPanel.Children.Add(new TextBlock
            {
                Text = "Esta plantilla no expone textos con nombre.",
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 10
            });
            return;
        }
        var map = TemplateMap();
        foreach (var field in fields)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock
            {
                Text = field.Name,
                Foreground = (Brush)FindResource("Ink"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            });
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var combo = new System.Windows.Controls.ComboBox
            {
                Width = 150,
                Background = (Brush)FindResource("Field"),
                Foreground = (Brush)FindResource("Ink")
            };
            combo.Items.Add("Título");
            combo.Items.Add("Subtítulo");
            combo.Items.Add("Texto fijo");
            combo.Items.Add("Dejar");
            var text = new System.Windows.Controls.TextBox
            {
                Width = 110,
                Margin = new Thickness(4, 0, 0, 0),
                IsEnabled = false
            };
            var mode = "keep";
            var fixedText = "";
            if (map is not null && map.TryGetValue(field.Name, out var rule))
            {
                if (rule.StartsWith("fixed:", StringComparison.OrdinalIgnoreCase))
                {
                    mode = "fixed";
                    fixedText = rule["fixed:".Length..];
                }
                else
                {
                    mode = rule.ToLowerInvariant();
                }
            }
            combo.SelectedIndex = mode switch { "title" => 0, "line" => 1, "fixed" => 2, _ => 3 };
            text.Text = fixedText;
            text.IsEnabled = mode == "fixed";
            combo.SelectionChanged += (_, _) => text.IsEnabled = combo.SelectedIndex == 2;
            line.Children.Add(combo);
            line.Children.Add(text);
            row.Children.Add(line);
            TitleFieldsPanel.Children.Add(row);
            _fieldModes[field.Name] = combo;
            _fieldTexts[field.Name] = text;
        }
    }

    private void ApplyFields_Click(object sender, RoutedEventArgs e)
    {
        var path = _session.TitleTemplatePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetStatus("Primero elige una plantilla.");
            return;
        }
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _fieldModes)
        {
            map[pair.Key] = pair.Value.SelectedIndex switch
            {
                0 => "title",
                1 => "line",
                2 => "fixed:" + _fieldTexts[pair.Key].Text,
                _ => "keep"
            };
        }
        _session.TitleFieldMaps ??= [];
        _session.TitleFieldMaps[path] = map;
        SaveSession();
        ApplyTemplate(false);
        if (_engine.OnAirIndex is not null)
            PublishBanner();
        SetStatus("Campos de la plantilla aplicados.");
    }

    private void ResetSeries_Click(object sender, RoutedEventArgs e)
    {
        _session.SeriesCursors.Clear();
        SaveSession();
        SetStatus("Secuencia de series reiniciada: el próximo «Escanear y armar» empieza desde el episodio 1.");
    }

    private void OpenSeriesConfig_Click(object sender, RoutedEventArgs e)
    {
        var window = new SeriesWindow(_session.SeriesSlots) { Owner = this };
        if (window.ShowDialog() == true && window.Result is not null)
        {
            _session.SeriesSlots = window.Result.ToList();
            _session.SeriesOn = true;
            SeriesBox.IsChecked = true;
            if (_session.SeriesSlots.Count > 0)
            {
                SeriesFolderBox.Text = _session.SeriesSlots[0].Root;
                SerTabTitleBox.Text = _session.SeriesSlots[0].Name;
                SerTabFolderBox.Text = _session.SeriesSlots[0].Root;
                SerTabHourBox.Text = _session.SeriesSlots[0].Start.ToString(@"hh\:mm");
                SerTabPassesBox.Text = _session.SeriesSlots[0].PassesPerDay.ToString();
                SerTabEpisodesBox.Text = _session.SeriesSlots[0].EpisodesPerPass.ToString();
                SerTabRepeatPassesBox.Text = _session.SeriesSlots[0].RepeatPassesPerDay.ToString();
            }
            SaveSession();
            SetStatus("Configuración de series guardada.");
        }
    }

    private void OpenScheduleConfig_Click(object sender, RoutedEventArgs e)
    {
        // Convertir SeriesSlots a FixedSlot
        var fixedSlots = new List<FixedSlot>();
        foreach (var s in _session.SeriesSlots)
        {
            fixedSlots.Add(new FixedSlot(s.Name, "Serie", s.Start, 1800, s.Root, s.PassesPerDay, s.EpisodesPerPass, true));
        }
        // Agregar slots de live si hay eventos programados
        foreach (var ev in _session.LiveEvents)
        {
            fixedSlots.Add(new FixedSlot(ev.Name, "Live", ev.Start.TimeOfDay, ev.Minutes * 60, "", 1, 1, true));
        }

        var window = new ScheduleWindow(fixedSlots) { Owner = this };
        if (window.ShowDialog() == true && window.Result is not null)
        {
            // Separar SeriesSlots y LiveEvents de vuelta
            _session.SeriesSlots = window.Result
                .Where(f => f.Kind == "Serie")
                .Select(f => new SeriesSlot(f.Name, f.RootPath ?? "", f.Start, f.PassesPerDay, f.EpisodesPerPass, true, 1))
                .ToList();
            _session.LiveEvents = window.Result
                .Where(f => f.Kind == "Live")
                .Select(f => new LiveEvent { Name = f.Name, Start = DateTime.Today.Add(f.Start), Minutes = (int)(f.DurationSeconds.GetValueOrDefault(3600) / 60) })
                .ToList();
            SaveSession();
            SetStatus("Programación profesional guardada.");
        }
    }

    private void RefreshNextEvents()
    {
        _nextEvents.Clear();
        if (_items.Count == 0)
            return;
        var start = _engine.OnAirIndex ?? 0;
        for (var offset = 0; offset < 9; offset++)
        {
            var index = start + offset;
            if (index >= _items.Count)
            {
                if (!_engine.Loop)
                    break;
                index %= _items.Count;
            }
            var item = _items[index];
            var duration = item.OutSeconds > item.InSeconds ? item.OutSeconds - item.InSeconds : 0;
            var length = duration > 0 ? TimeSpan.FromSeconds(duration).ToString(@"hh\:mm\:ss") : "--:--:--";
            var slot = string.IsNullOrWhiteSpace(item.Slot) ? "--:--" : item.Slot;
            _nextEvents.Add($"{slot}   ·   {item.Title}   ·   {length}   ·   {item.StatusText}");
        }
    }

    private void Source_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingSources)
            return;
        ProgramImage.Visibility = SourceVideo.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SetSceneLogo(SourceLogo.IsChecked == true);
        if (SourceBar.IsChecked == true)
        {
            _sceneBar = true;
            RefreshTitles();
            LowerThird.Visibility = Visibility.Visible;
            PublishBanner();
        }
        else
        {
            _sceneBar = false;
            HideTitles();
        }
        SceneBlack.Visibility = SourceBlack.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;
        _session.Volume = Math.Clamp(e.NewValue, 0, 1);
        _program?.SetVolume(_session.Volume);
    }

    private readonly Dictionary<string, (bool Ready, DateTime At)> _rootChecks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Comprueba un medio sin bloquear la interfaz cuando la unidad de red está caída.</summary>
    private bool MediaExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        if (IsLivePath(path))
            return true;
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
            return File.Exists(path);
        if (!_rootChecks.TryGetValue(root, out var state) || (DateTime.UtcNow - state.At).TotalSeconds > 20)
        {
            bool ready;
            try
            {
                ready = root.Length >= 2 && root[1] == ':' ? new DriveInfo(root).IsReady : Directory.Exists(root);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                ready = false;
            }
            state = (ready, DateTime.UtcNow);
            _rootChecks[root] = state;
        }
        return state.Ready && File.Exists(path);
    }
    private void List_RightClick(object sender, MouseButtonEventArgs e)
    {
        var row = System.Windows.Controls.ItemsControl.ContainerFromElement(List, (System.Windows.DependencyObject)e.OriginalSource)
            as System.Windows.Controls.DataGridRow;
        if (row is not null)
            List.SelectedItem = row.Item;
    }

    private void Ctx_OpenFolder(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not PlaylistItem item)
            return;
        if (IsLivePath(item.MediaPath))
        {
            SetStatus("Es una señal en directo: no tiene carpeta.");
            return;
        }
        if (!MediaExists(item.MediaPath))
        {
            SetStatus("El archivo no está disponible.");
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + item.MediaPath + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    private void Ctx_CopyPath(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not PlaylistItem item || string.IsNullOrWhiteSpace(item.MediaPath))
            return;
        try
        {
            Clipboard.SetText(item.MediaPath);
            SetStatus("Ruta copiada al portapapeles.");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            SetStatus("No se pudo copiar la ruta.");
        }
    }

    private void Ctx_Properties(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not PlaylistItem item)
            return;
        var duration = item.OutSeconds > item.InSeconds
            ? TimeSpan.FromSeconds(item.OutSeconds - item.InSeconds).ToString(@"hh\:mm\:ss")
            : item.DurationText;
        var text = $"Título: {item.Title}\n" +
                   $"Tipo: {item.Type}\n" +
                   $"Estado: {item.StatusText}\n" +
                   $"Duración: {duration}\n" +
                   $"Género: {item.Gender}\n" +
                   $"Medio: {item.MediaName}\n" +
                   $"Ruta: {item.MediaPath}";
        MessageBox.Show(this, text, "Propiedades del elemento", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ConsiderAutoStart()
    {
        var continuous = AutomationBox.IsChecked == true && LoopBox.IsChecked == true;
        if (!continuous || _inBreak || _items.Count == 0 || _engine.OnAirIndex is not null)
        {
            _idleSince = DateTime.MaxValue;
            return;
        }
        if (_idleSince == DateTime.MaxValue)
        {
            _idleSince = DateTime.Now;
            return;
        }
        if ((DateTime.Now - _idleSince).TotalSeconds < 8)
            return;
        _idleSince = DateTime.MaxValue;
        var index = -1;
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i].Status is not (ItemStatus.Aired or ItemStatus.Absent))
            {
                index = i;
                break;
            }
        }
        if (index < 0)
        {
            _engine.ResetFinished();
            index = 0;
        }
        _engine.Arm(index);
        List.SelectedIndex = index;
        Air(finished: false);
        SetStatus("Continuidad automática: " + _items[index].Title);
    }

    private static void Trace(string message)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "startup.log"),
                DateTime.Now.ToString("HH:mm:ss.fff ") + message + Environment.NewLine);
        }
        catch (Exception)
        {
        }
    }
    private bool _templatePanelBuilt;

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender) || _templatePanelBuilt)
            return;
        if (MainTabs.SelectedIndex != 3)
            return;
        _templatePanelBuilt = true;
        RefreshFieldsPanel();
        if (!string.IsNullOrWhiteSpace(_session.TitleTemplatePath))
            ApplyTemplate(false);
    }

    private string? WatchdogScript()
    {
        var baseDirectory = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDirectory, "watchdog", "PlayoutWatchdog.ps1"),
            Path.Combine(baseDirectory, "..", "watchdog", "PlayoutWatchdog.ps1"),
            Path.Combine(baseDirectory, "..", "..", "watchdog", "PlayoutWatchdog.ps1")
        };
        foreach (var candidate in candidates)
        {
            try
            {
                if (File.Exists(Path.GetFullPath(candidate)))
                    return Path.GetFullPath(candidate);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            {
            }
        }
        return null;
    }

    private static string WatchdogStopFile() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout", "watchdog.stop");

    private void SetMode247(bool enabled)
    {
        _session.Mode247 = enabled;
        var stop = WatchdogStopFile();
        if (enabled)
        {
            try
            {
                if (File.Exists(stop))
                    File.Delete(stop);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            var script = WatchdogScript();
            if (script is null)
            {
                SetStatus("No se encontró el vigilante (watchdog).");
                return;
            }
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                foreach (var argument in new[]
                {
                    "-NoProfile", "-WindowStyle", "Hidden", "-ExecutionPolicy", "Bypass", "-File", script
                })
                {
                    start.ArgumentList.Add(argument);
                }
                System.Diagnostics.Process.Start(start);
                SetStatus("Modo 24/7 activado: Playout se reabrirá si se cierra.");
            }
            catch (Exception ex)
            {
                SetStatus("No se pudo activar 24/7: " + ex.Message);
            }
        }
        else
        {
            try
            {
                File.WriteAllText(stop, "stop");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            SetStatus("Modo 24/7 desactivado: al cerrar, Playout se queda cerrado.");
        }
    }

    private void SetStatus(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetStatus(message));
            return;
        }
        StatusText.Text = message;
    }

    private sealed record OpenRequest(double InSeconds, bool Play);
}
