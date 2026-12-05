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

/// <summary>O "pontinho" no topo da tela: expande ao passar o mouse, sobrepõe outros programas e nunca rouba o foco.</summary>
public partial class OverlayWindow : Window
{
    const double PillW = 404, PillH = 66, WinW = 412, WinH = 70;
    static readonly Rect CollapsedRect = new((PillW - 48) / 2, 0, 48, 22);
    static readonly Rect ExpandedRect = new(0, 0, PillW, PillH);

    readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(650) };
    readonly DispatcherTimer _top = new() { Interval = TimeSpan.FromSeconds(5) };
    bool _expanded, _updating, _seeking;
    Core.Track? _seekTrack;
    readonly PlayerService _p = App.Player;

    public OverlayWindow()
    {
        InitializeComponent();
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
        _p.PropertyChanged += OnPlayerChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Closed += (_, _) =>
        {
            _p.PropertyChanged -= OnPlayerChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _top.Stop(); _leave.Stop();
        };
        UpdateUi();
    }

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
        AnimatePill(ExpandedRect, 270);
        Fade(Bg, 1, 180);
        Fade(Dot, 0, 140);
        Fade(PillContent, 1, 240);
        PillContent.IsHitTestVisible = true;
    }

    void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        PillContent.IsHitTestVisible = false;
        AnimatePill(CollapsedRect, 240);
        Fade(PillContent, 0, 150);
        Fade(Bg, 0, 240);
        Fade(Dot, 1, 240);
    }

    void AnimatePill(Rect target, int ms)
    {
        // Mantém o HWND e o layout fixos durante toda a transição.
        var from = PillClip.Rect;
        var animation = new RectAnimation(from, target, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 60);
        PillClip.Rect = target;
        PillClip.BeginAnimation(RectangleGeometry.RectProperty, animation);
    }

    static void Fade(UIElement el, double to, int ms)
    {
        double from = el.Opacity;
        el.Opacity = to;
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 60);
        el.BeginAnimation(OpacityProperty, animation);
    }

    // ---------- Estado do player ----------

    void OnPlayerChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerService.Position) && !_expanded) return;   // economiza trabalho com o ponto recolhido
        UpdateUi();
    }

    void UpdateUi()
    {
        _updating = true;
        try
        {
            var t = _p.Current;
            Dot.Fill = (Brush)FindResource(_p.IsPlaying ? "Accent" : "Muted");
            if (!_expanded) return;
            TitleTb.Text = !string.IsNullOrEmpty(_p.Error) ? _p.Error : t?.Title ?? "Nada tocando";
            SubTb.Text = t == null ? "Busque uma música na janela completa" : (_p.IsLoading ? _p.StatusText : t.Channel);
            PlayBtn.Content = _p.IsLoading ? "\uE895" : _p.PlayGlyph;
            MuteBtn.Content = _p.VolumeGlyph;
            VolSlider.Value = _p.Volume;
            Prog.IsEnabled = t != null && !_p.IsLoading && _p.Error == null && _p.Duration > 0;
            if (!_seeking)
                Prog.Value = _p.Duration > 0 ? Math.Clamp(_p.Position / _p.Duration, 0, 1) : 0;
        }
        finally { _updating = false; }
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
        if (!_updating && !_seeking && Prog.IsEnabled) SeekTo(e.NewValue);
    }

    void SeekTo(double fraction)
    {
        if (Prog.IsEnabled && _p.Duration > 0)
            _p.Seek(fraction * _p.Duration);
    }
}
