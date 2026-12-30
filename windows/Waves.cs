using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Onda.Core;

namespace Onda;

/// <summary>Uma camada de água. Speed = voltas por WaveMath.PeriodSeconds; o sinal é o sentido.</summary>
sealed record WaveLayer(Color Top, Color Bottom, double TopAlpha, double Speed, double Amp, double Phase, double Crest);

/// <summary>Move todas as ondas com um relógio só, que para quando nenhuma está visível.</summary>
static class WaveEngine
{
    static readonly WaveClock Clock = new();
    static readonly List<OndaFundo> Visible = new();
    static readonly DispatcherTimer Timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
    static readonly Stopwatch Watch = new();
    static bool _hooked;

    static readonly Color Sea0 = Rgb(0x061A26), Sea1 = Rgb(0x0A2A3C), Sea2 = Rgb(0x0E3B52), Sea3 = Rgb(0x13536E), Sea4 = Rgb(0x1A6E8F);

    static readonly WaveLayer[] Calm =
    {
        new(Sea1, Sea0, 0.92, -0.75, 1, 0, 0),
        new(Sea2, Sea1, 0.90, 1, 1.15, 1.9, 0.35)
    };

    static readonly WaveLayer[] Ocean =
    {
        new(Sea1, Sea0, 0.92, -0.7, 1, 0, 0),
        new(Sea2, Sea1, 0.90, 0.95, 1.15, 1.7, 0.25),
        new(Sea3, Sea2, 0.90, -1.3, 1.3, 3.1, 0.5),
        new(Sea4, Sea3, 0.82, 1.7, 1.1, 4.6, 0.8)
    };

    public static bool IsOcean => AppSettings.Current.WaveIntensity == AppSettings.Ocean;
    public static WaveLayer[] Layers => IsOcean ? Ocean : Calm;
    public static double Amplitude => IsOcean ? 1 : 0.62;

    /// <summary>Ondas paradas: ajuste do Onda, do Windows ou PC sem aceleração de vídeo.</summary>
    public static bool Still => AppSettings.Current.ReduceMotion || !SystemParameters.ClientAreaAnimation || RenderCapability.Tier >> 16 < 2;

    /// <summary>Tela do Windows bloqueada.</summary>
    public static bool Locked { get; private set; }

    static Action? _changed;
    /// <summary>Intensidade, movimento ou bloqueio da tela mudou.</summary>
    public static event Action? Changed
    {
        add { if (!_hooked) Hook(); _changed += value; }
        remove => _changed -= value;
    }

    public static void Add(OndaFundo w)
    {
        if (!_hooked) Hook();
        if (!Visible.Contains(w)) Visible.Add(w);
        w.Move(Clock, Still);
        Refresh();
    }

    public static void Remove(OndaFundo w) { if (Visible.Remove(w)) Refresh(); }

    /// <summary>Intensidade ou movimento mudou nas Configurações.</summary>
    public static void LookChanged()
    {
        foreach (var w in Visible) { w.Rebuild(); w.Move(Clock, Still); }
        Refresh();
        _changed?.Invoke();
    }

    static void Hook()
    {
        _hooked = true;
        Timer.Tick += (_, _) => Tick();
        App.Player.PropertyChanged += OnPlayerChanged;
        SystemParameters.StaticPropertyChanged += (_, e) => { if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) LookChanged(); };
        RenderCapability.TierChanged += (_, _) => LookChanged();
        var ui = Dispatcher.CurrentDispatcher;
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
            ui.InvokeAsync(() => { Locked = e.Reason == SessionSwitchReason.SessionLock; Refresh(); _changed?.Invoke(); });
        };
    }

    static void OnPlayerChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerService.IsPlaying)) Refresh();
    }

    /// <summary>Liga ou para o relógio. Chamar quando uma janela é minimizada ou restaurada.</summary>
    public static void Refresh()
    {
        bool run = !Locked && !Still && Visible.Exists(w => w.Moving);
        if (run == Timer.IsEnabled) return;
        if (run) { Watch.Restart(); Timer.Start(); }
        else Timer.Stop();
    }

    static void Tick()
    {
        double dt = Math.Min(0.1, Watch.Elapsed.TotalSeconds);
        Watch.Restart();
        bool more = Clock.Step(dt, App.Player.IsPlaying);
        foreach (var w in Visible) if (w.Moving) w.Move(Clock, still: false);
        if (!more) Timer.Stop();
    }

    static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
}

/// <summary>
/// Ondas de fundo, só decorativas, com a água na parte de baixo. Os desenhos são criados uma vez por tamanho;
/// a cada quadro só mudam posição e altura. Texto por cima precisa de um véu escuro.
/// </summary>
public sealed class OndaFundo : FrameworkElement
{
    const double Units = 200;
    const int Steps = 80;
    static readonly Color Foam = Color.FromRgb(0xDD, 0xF2, 0xFB);

    /// <summary>Altura das ondas, em 1/200 da altura do bloco.</summary>
    public static readonly DependencyProperty AmplitudeProperty = DependencyProperty.Register(
        nameof(Amplitude), typeof(double), typeof(OndaFundo), new PropertyMetadata(9.0, (d, _) => ((OndaFundo)d).Rebuild()));
    public double Amplitude { get => (double)GetValue(AmplitudeProperty); set => SetValue(AmplitudeProperty, value); }

    bool _frozen;
    /// <summary>Parada onde está, sem pesar no processador.</summary>
    public bool Frozen { get => _frozen; set { if (_frozen == value) return; _frozen = value; WaveEngine.Refresh(); } }
    internal bool Moving => !_frozen && _window?.WindowState != WindowState.Minimized;
    Window? _window;

    sealed record Part(DrawingVisual Area, DrawingVisual? Crest, ScaleTransform Scale, TranslateTransform Slide, WaveLayer Layer);

    readonly VisualCollection _visuals;
    readonly List<Part> _parts = new();
    WaveLayer[]? _built;

    public OndaFundo()
    {
        _visuals = new VisualCollection(this);
        IsHitTestVisible = false;
        ClipToBounds = true;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { WaveEngine.Remove(this); return; }
            _window = Window.GetWindow(this);
            if (!ReferenceEquals(_built, WaveEngine.Layers)) Rebuild();   // a intensidade mudou com a tela escondida
            WaveEngine.Add(this);
        };
    }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Rebuild();
        if (IsVisible) WaveEngine.Add(this);
    }

    internal void Rebuild()
    {
        _visuals.Clear();
        _parts.Clear();
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        _built = WaveEngine.Layers;
        double unit = h / Units, floor = h * 1.2;
        for (int i = 0; i < _built.Length; i++)
        {
            var l = _built[i];
            double amp = Amplitude * WaveEngine.Amplitude * l.Amp, level = 78 + i * 22;
            // Duas voltas lado a lado: ao deslizar uma largura, a borda nunca aparece.
            var line = new Point[Steps * 2 + 1];
            for (int s = 0; s < line.Length; s++)
            {
                double x = (double)s / Steps;
                line[s] = new Point(x * w, (level + amp * WaveMath.Curve(x, l.Phase)) * unit);
            }

            var scale = new ScaleTransform(1, 1, 0, h);
            var slide = new TranslateTransform();
            var move = new TransformGroup { Children = { scale, slide } };

            var fill = new LinearGradientBrush(
                Color.FromArgb((byte)(l.TopAlpha * 255), l.Top.R, l.Top.G, l.Top.B), l.Bottom,
                new Point(0, (level - amp) * unit), new Point(0, floor)) { MappingMode = BrushMappingMode.Absolute };
            fill.Freeze();
            var area = new DrawingVisual { Transform = move };
            using (var dc = area.RenderOpen()) dc.DrawGeometry(fill, null, Shape(line, new Point(2 * w, floor), new Point(0, floor)));
            _visuals.Add(area);

            DrawingVisual? crest = null;
            if (l.Crest > 0)
            {
                var pen = new Pen(new SolidColorBrush(Foam), 1.4);
                pen.Freeze();
                crest = new DrawingVisual { Transform = move };
                using (var dc = crest.RenderOpen()) dc.DrawGeometry(null, pen, Shape(line));
                _visuals.Add(crest);
            }
            _parts.Add(new Part(area, crest, scale, slide, l));
        }
    }

    static StreamGeometry Shape(Point[] line, params Point[] close)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(line[0], close.Length > 0, close.Length > 0);
            c.PolyLineTo(line[1..], true, true);
            if (close.Length > 0) c.PolyLineTo(close, true, false);
        }
        g.Freeze();
        return g;
    }

    internal void Move(WaveClock clock, bool still)
    {
        double energy = still ? 0.4 : clock.Energy;
        double height = still ? 0.74 : 0.55 + 0.45 * energy;
        for (int i = 0; i < _parts.Count; i++)
        {
            var p = _parts[i];
            p.Slide.X = WaveMath.Offset(i, p.Layer.Speed, clock.Time) * ActualWidth;
            if (Math.Abs(p.Scale.ScaleY - height) > 0.0005) p.Scale.ScaleY = height;
            if (p.Crest == null) continue;
            double alpha = (0.14 + 0.1 * energy) * p.Layer.Crest;
            if (Math.Abs(p.Crest.Opacity - alpha) > 0.001) p.Crest.Opacity = alpha;
        }
    }
}
