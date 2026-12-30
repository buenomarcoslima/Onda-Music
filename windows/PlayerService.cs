using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using NAudio.Wave;
using Onda.Core;

namespace Onda;

/// <summary>Reprodução de áudio pelo dispositivo de saída do Windows e controle da fila.</summary>
public sealed class PlayerService : ObservableBase
{
    readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    WaveOutEvent? _output;
    WaveStream? _audio;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly Random _rng = new();
    List<Track> _queue = new();
    List<int> _order = new();
    int _pos = -1;
    CancellationTokenSource? _cts;
    int _failStreak;

    public PlayerService()
    {
        _timer.Tick += (_, _) => Tick();
        var s = AppSettings.Current;
        _shuffle = s.Shuffle;
        _repeat = s.Repeat;
        _volume = s.Volume;
    }

    Track? _current;
    public Track? Current { get => _current; private set { if (Set(ref _current, value)) { Raise(nameof(HasTrack)); } } }
    public bool HasTrack => _current != null;

    bool _isPlaying;
    public bool IsPlaying { get => _isPlaying; private set { if (Set(ref _isPlaying, value)) Raise(nameof(PlayGlyph)); } }
    public string PlayGlyph => IsPlaying ? "\uE769" : "\uE768";

    bool _isLoading;
    public bool IsLoading { get => _isLoading; private set { if (Set(ref _isLoading, value)) Raise(nameof(StatusText)); } }

    double _loadProgress;
    public double LoadProgress { get => _loadProgress; private set { if (Set(ref _loadProgress, value)) Raise(nameof(StatusText)); } }

    string? _error;
    public string? Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(StatusText)); } }

    public string StatusText => Error ?? (IsLoading ? (LoadProgress > 0.01 ? $"Carregando {LoadProgress * 100:0}%…" : "Carregando…") : "");

    double _position;
    public double Position { get => _position; private set => Set(ref _position, value); }

    double _duration;
    public double Duration { get => _duration; private set => Set(ref _duration, value); }

    double _volume;
    public double Volume
    {
        get => _volume;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (!Set(ref _volume, value)) return;
            if (_output != null) _output.Volume = (float)(value * value);
            AppSettings.Current.Volume = value;
            Raise(nameof(VolumeGlyph));
        }
    }
    public string VolumeGlyph => _volume <= 0.001 ? "\uE74F" : "\uE767";

    bool _shuffle;
    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (!Set(ref _shuffle, value)) return;
            AppSettings.Current.Shuffle = value;
            if (_queue.Count > 0 && _pos >= 0) { int cur = _order[_pos]; BuildOrder(cur); QueueChanged?.Invoke(); }
        }
    }

    int _repeat;
    public int Repeat
    {
        get => _repeat;
        set { if (Set(ref _repeat, value)) { AppSettings.Current.Repeat = value; Raise(nameof(RepeatGlyph)); } }
    }
    public string RepeatGlyph => _repeat == 2 ? "\uE8ED" : "\uE8EE";
    public void CycleRepeat() => Repeat = (Repeat + 1) % 3;

    // ---------- Controle ----------

    public void PlayQueue(IList<Track> tracks, int start)
    {
        if (tracks.Count == 0) return;
        _queue = tracks.ToList();
        start = Math.Clamp(start, 0, _queue.Count - 1);
        BuildOrder(start);
        _failStreak = 0;
        _ = LoadCurrentAsync();
    }

    /// <summary>A fila ou a posição nela mudou.</summary>
    public event Action? QueueChanged;

    /// <summary>Próximas faixas, já na ordem do aleatório.</summary>
    public List<Track> Upcoming(int max) =>
        _pos < 0 ? new() : _order.Skip(_pos + 1).Take(max).Select(i => _queue[i]).ToList();

    /// <summary>Pula para a faixa que está a "ahead" posições da próxima (0 = a próxima).</summary>
    public void PlayUpcoming(int ahead)
    {
        if (_pos < 0 || ahead < 0 || _pos + 1 + ahead >= _order.Count) return;
        _pos += 1 + ahead;
        _failStreak = 0;
        _ = LoadCurrentAsync();
    }

    public void PlayOne(Track t) => PlayQueue(new[] { t }, 0);

    void BuildOrder(int first)
    {
        _order = Enumerable.Range(0, _queue.Count).ToList();
        if (_shuffle && _order.Count > 1)
        {
            for (int i = _order.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (_order[i], _order[j]) = (_order[j], _order[i]);
            }
            _order.Remove(first);
            _order.Insert(0, first);
            _pos = 0;
        }
        else _pos = first;
    }

    public void Toggle()
    {
        if (Current == null || IsLoading) return;
        if (_output == null) { _ = LoadCurrentAsync(); return; }
        if (IsPlaying) { _output.Pause(); IsPlaying = false; _timer.Stop(); }
        else { _output.Play(); IsPlaying = true; _timer.Start(); }
    }

    public void Stop()
    {
        _cts?.Cancel();
        CloseAudio();
        IsPlaying = false; IsLoading = false;
    }

    public void Next() => Advance(manual: true);

    void Advance(bool manual)
    {
        if (_queue.Count == 0 || _pos < 0) return;
        if (_pos + 1 < _order.Count) _pos++;
        else if (Repeat == 1) { if (Shuffle) BuildOrder(_order[_pos]); _pos = Shuffle ? 1 % Math.Max(1, _order.Count) : 0; }
        else
        {
            if (manual) return;
            // fim da fila: volta ao início, pausado
            Seek(0); IsPlaying = false; _timer.Stop();
            return;
        }
        _ = LoadCurrentAsync();
    }

    public void Prev()
    {
        if (_queue.Count == 0 || _pos < 0) return;
        if (Position > 3 && _audio != null) { Seek(0); return; }
        if (_pos > 0) _pos--;
        else if (Repeat == 1) _pos = _order.Count - 1;
        else { Seek(0); return; }
        _ = LoadCurrentAsync();
    }

    public void Seek(double seconds)
    {
        if (_audio == null) return;
        seconds = Math.Clamp(seconds, 0, Duration);
        _audio.CurrentTime = TimeSpan.FromSeconds(seconds);
        Position = seconds;
    }

    void OnEnded()
    {
        if (Repeat == 2) { Seek(0); _output?.Play(); ResetListened(); return; }
        Advance(manual: false);
    }

    void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(sender, _output)) return;
            if (e.Exception == null) { OnEnded(); return; }
            AppPaths.Log("Saída de áudio: " + e.Exception.Message);
            CloseAudio();
            IsPlaying = false;
            Error = "Falha na saída de áudio do Windows: " + e.Exception.Message;
        });
    }

    void CloseAudio()
    {
        _timer.Stop();
        var output = _output;
        _output = null;
        if (output != null)
        {
            output.PlaybackStopped -= OnPlaybackStopped;
            try { output.Dispose(); }
            catch (Exception ex) { AppPaths.Log("Ao fechar a saída de áudio: " + ex.Message); }
        }
        _audio?.Dispose();
        _audio = null;
    }

    void SkipOnFailure()
    {
        if (_failStreak++ < 3 && _pos + 1 < _order.Count)
            DispatcherHelper.After(1200, () => { if (Error != null) { Advance(manual: true); } });
    }

    async Task LoadCurrentAsync()
    {
        _cts?.Cancel();
        Track t;
        try { t = _queue[_order[_pos]]; }
        catch (Exception ex) { AppPaths.Log("Fila inválida: " + ex.Message); return; }
        using var cts = new CancellationTokenSource();
        _cts = cts;
        AppPaths.Log("Tocando " + t.Id + " - " + t.Title);
        if (_current != null) _current.IsCurrent = false;
        Current = t;
        t.IsCurrent = true;
        QueueChanged?.Invoke();
        ResetListened();
        Error = null; IsLoading = true; LoadProgress = 0; Position = 0; Duration = t.Duration; IsPlaying = false;
        CloseAudio();

        try
        {
            if (!AudioCache.Has(t.Id) && !Core.Tools.AllReady)
            {
                IsLoading = false;
                Error = "Os componentes ainda estão sendo preparados. Tente em instantes.";
                return;
            }
            var prog = new Progress<double>(p => { if (cts == _cts) LoadProgress = p; });
            var path = await AudioCache.GetAsync(t, prog, cts.Token);
            AppPaths.Log("Abrindo " + path);
            var audio = await AudioDecoder.OpenAsync(path, cts.Token);
            if (cts.IsCancellationRequested) { audio.Dispose(); return; }
            _audio = audio;
            _output = new WaveOutEvent { DesiredLatency = 120 };
            _output.Init(audio);
            _output.Volume = (float)(_volume * _volume);
            _output.PlaybackStopped += OnPlaybackStopped;
            _output.Play();
            Duration = audio.TotalTime.TotalSeconds;
            IsLoading = false; IsPlaying = true; _failStreak = 0;
            _timer.Start();
            Prefetch();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            CloseAudio();
            AppPaths.Log("Falha ao carregar " + t.Id + ": " + ex.Message);
            IsLoading = false; IsPlaying = false;
            Error = ex.Message;
            SkipOnFailure();
        }
        finally { if (cts == _cts) _cts = null; }
    }

    void Prefetch()
    {
        try
        {
            if (_pos + 1 >= _order.Count) return;
            var next = _queue[_order[_pos + 1]];
            if (AudioCache.Has(next.Id)) return;
            _ = AudioCache.GetAsync(next, null, CancellationToken.None, prefetch: true)
                .ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }
        catch { }
    }

    void Tick()
    {
        if (_audio != null) Position = _audio.CurrentTime.TotalSeconds;
        CountListened();
    }

    // ---- histórico: a faixa conta como ouvida depois de 30 s tocando (ou quase inteira, se for mais curta)
    double _listened;
    bool _counted;
    DateTime _lastTick = DateTime.MinValue;

    void ResetListened() { _listened = 0; _counted = false; _lastTick = DateTime.MinValue; }

    void CountListened()
    {
        var now = DateTime.UtcNow;
        double dt = (now - _lastTick).TotalSeconds;
        _lastTick = now;
        if (_counted || !IsPlaying || _current == null) return;
        if (dt > 0 && dt < 2) _listened += dt;   // pausas e travadas não contam
        double need = Duration > 0 ? Math.Min(30, Math.Max(1, Duration - 1)) : 30;
        if (_listened < need) return;
        _counted = true;
        Onda.Core.History.RecordPlay(_current);   // aba Início: "Tocou recentemente", "Sua semana"
    }
}

static class DispatcherHelper
{
    public static void After(int ms, Action a)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); a(); };
        t.Start();
    }
}
