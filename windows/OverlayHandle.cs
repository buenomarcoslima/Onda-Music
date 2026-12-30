using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Onda.Core;

namespace Onda;

/// <summary>
/// Aba recolhida do botão flutuante: onda em miniatura, ponto de estado e seta. A janela transparente é desenhada
/// pelo processador, então os quadros são poucos: a onda anda no máximo 3,5 px por segundo e não precisa de mais.
/// </summary>
public sealed class OndaPuxador : FrameworkElement
{
    const double WaveW = 42, WaveH = 13, WaveX = 12, WaveY = 8.5, DotX = 63, MidY = 15, ArrowX = 78;
    const int Steps = 28;

    // Do fundo para a frente; a última camada leva a cor do estado (Fill nulo).
    static readonly (int? Fill, double Seconds, double Phase)[] Ocean =
        { (0x0E3B52, 26, 0), (0x13536E, -21, 1.7), (0x1A6E8F, 16, 3.1), (null, -12, 4.6) };
    static readonly (int? Fill, double Seconds, double Phase)[] Calm = { (0x13536E, -21, 1.7), (null, -12, 4.6) };

    readonly VisualCollection _visuals;
    readonly List<(TranslateTransform Slide, double Seconds)> _layers = new();
    readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    readonly Stopwatch _watch = new();
    DrawingVisual? _pulse;
    ScaleTransform? _pulseScale;
    double _time, _beat, _pulseSeconds;

    public OndaPuxador()
    {
        _visuals = new VisualCollection(this);
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => Step();
    }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    /// <summary>Redesenha com a cor do estado e a intensidade atual das ondas.</summary>
    public void Draw(Color color, double waveOpacity)
    {
        _visuals.Clear();
        _layers.Clear();
        var state = new SolidColorBrush(color);
        state.Freeze();

        var wave = new ContainerVisual { Offset = new Vector(WaveX, WaveY), Opacity = waveOpacity, Clip = new RectangleGeometry(new Rect(0, 0, WaveW, WaveH)) };
        var set = WaveEngine.IsOcean ? Ocean : Calm;
        for (int i = 0; i < set.Length; i++)
        {
            var (fill, seconds, phase) = set[i];
            double level = 4 + i * 5.0 / (set.Length - 1);
            var shape = new StreamGeometry();
            using (var c = shape.Open())
            {
                c.BeginFigure(new Point(0, WaveH), true, true);
                for (int s = 0; s <= Steps * 2; s++)
                {
                    double x = (double)s / Steps;
                    c.LineTo(new Point(x * WaveW, level + 1.7 * WaveMath.Curve(x, phase)), false, false);
                }
                c.LineTo(new Point(2 * WaveW, WaveH), false, false);
            }
            shape.Freeze();
            var brush = state;
            if (fill is { } v) { brush = new SolidColorBrush(Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v)); brush.Freeze(); }
            var slide = new TranslateTransform();
            var layer = new DrawingVisual { Transform = slide };
            using (var dc = layer.RenderOpen()) dc.DrawGeometry(brush, null, shape);
            wave.Children.Add(layer);
            _layers.Add((slide, seconds));
        }
        _visuals.Add(wave);

        var marks = new DrawingVisual();
        using (var dc = marks.RenderOpen())
        {
            dc.DrawEllipse(state, null, new Point(DotX, MidY), 3, 3);
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x9A, 0xA6, 0xB8)), 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawLine(pen, new Point(ArrowX - 3.5, MidY - 1.7), new Point(ArrowX, MidY + 1.8));
            dc.DrawLine(pen, new Point(ArrowX, MidY + 1.8), new Point(ArrowX + 3.5, MidY - 1.7));
        }
        _visuals.Add(marks);

        _pulseScale = new ScaleTransform(1, 1, DotX, MidY);
        _pulse = new DrawingVisual { Transform = _pulseScale, Opacity = 0 };
        using (var dc = _pulse.RenderOpen())
        {
            var pen = new Pen(state, 1);
            pen.Freeze();
            dc.DrawEllipse(null, pen, new Point(DotX, MidY), 6.5, 6.5);
        }
        _visuals.Add(_pulse);
        Place();
    }

    /// <summary>Anda com a onda; pulseSeconds é o ritmo do ponto. Zero para tudo.</summary>
    public void Run(double pulseSeconds)
    {
        if (pulseSeconds == _pulseSeconds) return;
        _pulseSeconds = pulseSeconds;
        _beat = 0;
        if (pulseSeconds <= 0)
        {
            _timer.Stop();
            if (_pulse != null) _pulse.Opacity = 0;
            return;
        }
        _timer.Interval = TimeSpan.FromMilliseconds(pulseSeconds < 2 ? 50 : 125);
        _watch.Restart();
        _timer.Start();
    }

    void Step()
    {
        double dt = Math.Min(0.5, _watch.Elapsed.TotalSeconds);
        _watch.Restart();
        _time += dt;
        _beat = (_beat + dt / _pulseSeconds) % 1;
        Place();
    }

    void Place()
    {
        foreach (var (slide, seconds) in _layers)
        {
            double turn = _time / seconds;
            slide.X = -(turn - Math.Floor(turn)) * WaveW;
        }
        if (_pulse == null || _pulseScale == null) return;
        double grow = _pulseSeconds > 0 ? Math.Min(1, _beat / 0.7) : 1;
        double eased = 1 - (1 - grow) * (1 - grow);
        _pulse.Opacity = 0.55 * (1 - eased);
        _pulseScale.ScaleX = _pulseScale.ScaleY = 1 + 0.7 * eased;
    }
}
