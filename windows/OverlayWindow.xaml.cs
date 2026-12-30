using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Onda.Core;

namespace Onda;

/// <summary>A aba no topo da tela: vira um cartão ao passar o mouse, sobrepõe outros programas e nunca rouba o foco.</summary>
public partial class OverlayWindow : Window
{
    const double PillW = 464, PillH = 84, WinW = 480, WinH = 96, Above = 24;
    // Começam acima da tela para só os cantos de baixo aparecerem arredondados; o meio pixel deixa o contorno nítido.
    static readonly Rect CollapsedRect = new((PillW - 96) / 2 + 0.5, -Above, 95, 30 + Above - 0.5);
    static readonly Rect ExpandedRect = new(0.5, -Above, PillW - 1, PillH + Above - 0.5);

    enum State { None, Empty, Paused, Playing, Loading, Error }

    readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(650) };
    readonly DispatcherTimer _top = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly RectangleGeometry _shape = new(CollapsedRect, 15, 15);
    bool _expanded, _updating, _seeking, _busy;
    State _state;
    string? _coverPath;
    Core.Track? _seekTrack;
    readonly PlayerService _p = App.Player;

    public OverlayWindow()
    {
        InitializeComponent();
        Pill.Clip = Edge.Data = _shape;
        // Sombra em contornos sobrepostos: um efeito de desfoque pesaria nesta janela transparente.
        for (int width = 2; width <= 14; width += 2)
            Shadow.Children.Add(new System.Windows.Shapes.Path { Data = _shape, Stroke = Solid(0x10000000), StrokeThickness = width });
        Left = -2000; Top = 0;
        SourceInitialized += (_, _) => { Native.MakeOverlay(this); Reposition(); };
        _leave.Tick += (_, _) =>
        {
            _leave.Stop();
            if (!Pill.IsMouseOver && !Pill.IsMouseCaptureWithin && Pill.ContextMenu?.IsOpen != true) Collapse();
        };
        Pill.ContextMenu!.Closed += (_, _) => ScheduleCollapse();
        Prog.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) =>
        {
            _seeking = true;
            _seekTrack = _p.Current;
        }));
        Prog.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            _seeking = false;
            if (!e.Canceled && ReferenceEquals(_seekTrack, _p.Current)) SeekTo(Prog.Value);
            _seekTrack = null;
            UpdateUi();
        }));
        _top.Tick += (_, _) => Native.KeepTopmost(this);
        _top.Start();
        WaveEngine.Changed += OnWavesChanged;
        _p.PropertyChanged += OnPlayerChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Closed += (_, _) =>
        {
            _p.PropertyChanged -= OnPlayerChanged;
            WaveEngine.Changed -= OnWavesChanged;
            Handle.Run(0);
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _top.Stop(); _leave.Stop();
        };
        ApplyLook();
    }

    void OnWavesChanged() => ApplyLook();

    void OnDisplayChanged(object? s, EventArgs e) => Dispatcher.InvokeAsync(Reposition);

    public void Reposition()
    {
        double w = SystemParameters.PrimaryScreenWidth;
        double center = AppSettings.Current.OverlayPosition switch
        {
            "left" => w * 0.2,
            "right" => w * 0.8,
            _ => w / 2
        };
        Width = WinW;
        Height = WinH;
        Left = Math.Clamp(center - WinW / 2, 0, Math.Max(0, w - WinW));
        Top = 0;
    }

    // ---------- Expandir / recolher ----------

    void Pill_MouseEnter(object sender, MouseEventArgs e) { _leave.Stop(); Expand(); }
    void Pill_MouseDown(object sender, MouseButtonEventArgs e) => Expand();   // toque e caneta
    void Pill_MouseLeave(object sender, MouseEventArgs e) => ScheduleCollapse();
    void Pill_LostMouseCapture(object sender, MouseEventArgs e) => ScheduleCollapse();

    void ScheduleCollapse()
    {
        _leave.Stop();
        if (!Pill.IsMouseOver) _leave.Start();
    }

    void Expand()
    {
        if (_expanded) return;
        _expanded = true;
        UpdateUi();
        Morph(ExpandedRect, 22, 280, 0.16, 1, 0.3, 1);
        Fade(Handle, 0, 70);
        Fade(Shadow, 1, 180);
        Fade(Veil, 1, 180);
        Fade(PillContent, 1, 220, 80);
        Slide(0, 260);
        PillContent.IsHitTestVisible = true;
    }

    void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        PillContent.IsHitTestVisible = false;
        Morph(CollapsedRect, 15, 220, 0.4, 0, 1, 1);
        Fade(PillContent, 0, 140);
        Slide(-4, 160);
        Fade(Veil, 0, 140);
        Fade(Shadow, 0, 180);
        Fade(Handle, 1, 140, 100);
        UpdateMotion();
    }

    /// <summary>Com "Reduzir movimento" as transições ficam quase instantâneas.</summary>
    static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(WaveEngine.Still ? Math.Min(ms, 80) : ms);

    void Morph(Rect target, double radius, int ms, double x1, double y1, double x2, double y2)
    {
        // Mantém o HWND e o layout fixos durante toda a transição: só a geometria muda.
        var end = KeyTime.FromTimeSpan(Ms(ms));
        var rect = new RectAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        rect.KeyFrames.Add(new DiscreteRectKeyFrame(_shape.Rect, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        rect.KeyFrames.Add(new SplineRectKeyFrame(target, end, new KeySpline(x1, y1, x2, y2)));
        var round = new DoubleAnimation(_shape.RadiusX, radius, Ms(ms)) { FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(rect, 60);
        Timeline.SetDesiredFrameRate(round, 60);
        _shape.Rect = target;
        _shape.RadiusX = _shape.RadiusY = radius;
        _shape.BeginAnimation(RectangleGeometry.RectProperty, rect);
        _shape.BeginAnimation(RectangleGeometry.RadiusXProperty, round);
        _shape.BeginAnimation(RectangleGeometry.RadiusYProperty, round);
    }

    static void Fade(UIElement el, double to, int ms, int delay = 0)
    {
        double from = el.Opacity;
        el.Opacity = to;
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        var start = WaveEngine.Still ? TimeSpan.Zero : TimeSpan.FromMilliseconds(delay);
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(start)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(to, KeyTime.FromTimeSpan(start + Ms(ms))));
        Timeline.SetDesiredFrameRate(animation, 60);
        el.BeginAnimation(OpacityProperty, animation);
    }

    void Slide(double to, int ms)
    {
        var animation = new DoubleAnimation(ContentShift.Y, to, Ms(ms)) { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase() };
        ContentShift.Y = to;
        ContentShift.BeginAnimation(TranslateTransform.YProperty, animation);
    }

    // ---------- Aparência ----------

    static Brush Vertical(params (uint Argb, double Offset)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (argb, offset) in stops) b.GradientStops.Add(new GradientStop(Argb(argb), offset));
        b.Freeze();
        return b;
    }

    static Color Argb(uint v) => Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);

    static Brush Solid(uint argb)
    {
        var b = new SolidColorBrush(Argb(argb));
        b.Freeze();
        return b;
    }

    /// <summary>Calmo ou Oceano, conforme as Configurações.</summary>
    void ApplyLook()
    {
        bool ocean = WaveEngine.IsOcean;
        Bg.Background = ocean ? Vertical((0xEB071624, 0), (0xE606111D, 1)) : Vertical((0xF70C1927, 0), (0xF509131F, 1));
        Edge.Stroke = Solid(ocean ? 0x477FD3F2u : 0x3D7FD3F2u);
        Veil.Background = ocean
            ? Vertical((0xE6071422, 0), (0xCC071422, 0.54), (0x8A071422, 0.76), (0xBD071422, 1))
            : Vertical((0xF508111B, 0), (0xE008111B, 0.56), (0x9E08111B, 0.78), (0xC708111B, 1));
        Sea.Height = ocean ? 58 : 42;
        _state = State.None;   // força redesenhar a aba
        UpdateUi();
    }

    void ApplyState(State state)
    {
        if (state == _state) return;
        _state = state;
        Handle.Draw(state switch
        {
            State.Playing => Argb(0xFF3F8CF4),
            State.Loading => Argb(0xFF7FD3F2),
            State.Error => Argb(0xFFFF6B81),
            State.Paused => Argb(0xFF9AA6B8),
            _ => Argb(0xFF6B7789)
        }, state == State.Empty ? 0.62 : state == State.Paused ? 0.82 : 1);

        bool loading = state == State.Loading, empty = state == State.Empty, error = state == State.Error;
        TitleTb.Foreground = (Brush)FindResource(error ? "Coral" : empty ? "Text2" : "Text");
        SubTb.Foreground = (Brush)FindResource(empty ? "Muted" : "Text2");
        PlayGlyph.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
        Spinner.Visibility = Loading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        Prog.Visibility = loading ? Visibility.Hidden : Visibility.Visible;
        PlayBtn.IsEnabled = !loading && !empty;
        PrevBtn.IsEnabled = NextBtn.IsEnabled = !empty;
        PlayBtn.ToolTip = error ? "Tentar de novo" : "Reproduzir / Pausar";
        CoverError.Visibility = error ? Visibility.Visible : Visibility.Collapsed;
        Sea.Opacity = empty || error ? 0.55 : 1;
        _coverPath = null;
    }

    /// <summary>Liga só o que está à vista: a onda da aba, ou as do cartão aberto.</summary>
    void UpdateMotion()
    {
        bool alive = _state is State.Playing or State.Loading;
        Sea.Frozen = !alive;
        Sea.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        bool still = WaveEngine.Still || WaveEngine.Locked;
        Handle.Run(_expanded || still || !alive ? 0 : _state == State.Loading ? 1.25 : 4);

        bool busy = _expanded && !still && _state == State.Loading;
        if (busy == _busy) return;
        _busy = busy;
        Spin.BeginAnimation(RotateTransform.AngleProperty, busy ? Loop(0, 360, 0.9) : null);
        LoadShift.BeginAnimation(TranslateTransform.XProperty, busy ? Loop(-140, 370, 1.6) : null);
    }

    static DoubleAnimation Loop(double from, double to, double seconds)
    {
        var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(a, 30);
        return a;
    }

    void UpdateCover()
    {
        // No vazio e no erro a capa dá lugar a um ícone.
        var path = _state is State.Empty or State.Error ? "" : _p.Current?.ThumbPath ?? "";
        if (path == _coverPath) return;
        _coverPath = path;
        var image = path == "" ? null : new PathToImageConverter().Convert(path, typeof(ImageSource), null!, null!) as ImageSource;
        CoverSea.Visibility = image == null && _state != State.Error ? Visibility.Visible : Visibility.Collapsed;
        Cover.Background = image != null ? new ImageBrush(image) { Stretch = Stretch.UniformToFill } : Solid(_state == State.Error ? 0x24FF6B81u : 0x1A7FD3F2u);
    }

    // ---------- Estado do player ----------

    void OnPlayerChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerService.Position) && !_expanded) return;   // economiza trabalho com a aba recolhida
        UpdateUi();
    }

    void UpdateUi()
    {
        _updating = true;
        try
        {
            var t = _p.Current;
            ApplyState(t == null ? State.Empty : _p.Error != null ? State.Error : _p.IsLoading ? State.Loading : _p.IsPlaying ? State.Playing : State.Paused);
            UpdateMotion();
            if (!_expanded) return;
            bool error = _state == State.Error;
            TitleTb.Text = error ? "Não foi possível tocar" : t?.Title ?? "Nada tocando";
            SubTb.Text = t == null ? "Busque na janela completa" : _p.IsLoading || error ? _p.StatusText : t.Channel;
            // O texto cortado aparece inteiro ao parar o mouse em cima.
            TitleTb.ToolTip = t?.Title;
            SubTb.ToolTip = error ? _p.Error : null;
            UpdateCover();
            PlayGlyph.Text = _p.PlayGlyph;
            MuteBtn.Content = _p.VolumeGlyph;
            MuteBtn.ToolTip = _p.Volume > 0.001 ? "Mudo" : "Ativar som";
            VolSlider.Value = _p.Volume;
            Prog.IsEnabled = t != null && !_p.IsLoading && _p.Error == null && _p.Duration > 0;
            DurTb.Text = t != null && _p.Duration > 0 ? Core.Track.FormatTime(_p.Duration) : "0:00";
            if (_seeking) return;
            Prog.Value = _p.Duration > 0 ? Math.Clamp(_p.Position / _p.Duration, 0, 1) : 0;
            PosTb.Text = Core.Track.FormatTime(_p.Position);
        }
        finally { _updating = false; }
    }

    void Menu_Opened(object sender, RoutedEventArgs e)
    {
        var state = _state switch
        {
            State.Playing => "Tocando",
            State.Paused => "Pausado",
            State.Loading => "Carregando",
            State.Error => "Erro ao tocar",
            _ => "Nada tocando"
        };
        MenuState.Text = _p.Current is { } t ? state + " · " + t.Title : state;
    }

    // ---------- Botões ----------

    void Prev_Click(object s, RoutedEventArgs e) => _p.Prev();
    void Play_Click(object s, RoutedEventArgs e) => _p.Toggle();
    void Next_Click(object s, RoutedEventArgs e) => _p.Next();
    void Expand_Click(object s, RoutedEventArgs e) { App.ShowMain(); Collapse(); }
    void Open_Click(object s, RoutedEventArgs e) => App.ShowMain();
    void Exit_Click(object s, RoutedEventArgs e) => App.ExitApp();

    double _lastVol = 0.7;
    void Mute_Click(object s, RoutedEventArgs e)
    {
        if (_p.Volume > 0.001) { _lastVol = _p.Volume; _p.Volume = 0; }
        else _p.Volume = _lastVol > 0.001 ? _lastVol : 0.7;
    }

    void Vol_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating) return;
        _p.Volume = e.NewValue;
    }

    void Pill_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_expanded) return;
        _p.Volume = Math.Clamp(_p.Volume + 0.05 * e.Delta / 120.0, 0, 1);
        e.Handled = true;
    }

    void Seek_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_seeking) PosTb.Text = Core.Track.FormatTime(e.NewValue * _p.Duration);
        else if (!_updating && Prog.IsEnabled) SeekTo(e.NewValue);
    }

    void SeekTo(double fraction)
    {
        if (Prog.IsEnabled && _p.Duration > 0)
            _p.Seek(fraction * _p.Duration);
    }
}
