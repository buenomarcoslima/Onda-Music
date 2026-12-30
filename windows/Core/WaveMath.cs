using System;

namespace Onda.Core;

/// <summary>Curvas das ondas do mar. Mesma conta do Android (Waves.kt).</summary>
public static class WaveMath
{
    public const double PeriodSeconds = 52;

    /// <summary>Curva que se repete a cada volta (x de 0 a 1), para o laço não mostrar emenda.</summary>
    public static double Curve(double x, double phase)
    {
        double t = 2 * Math.PI * x;
        return Math.Sin(t + phase) + 0.42 * Math.Sin(2 * t + phase * 1.7) + 0.16 * Math.Sin(3 * t + phase * 0.6);
    }

    /// <summary>Deslocamento da camada em larguras do bloco, sempre em [-1, 0).</summary>
    public static double Offset(int index, double speed, double time)
    {
        double turns = -index * 0.27 + speed * time / PeriodSeconds;
        double f = turns - Math.Floor(turns);
        return f >= 1 ? -1 : f - 1;
    }
}

/// <summary>Tempo e altura das ondas. Um só para todas as que estão na tela.</summary>
public sealed class WaveClock
{
    public const double AttackSeconds = 0.22, DecaySeconds = 0.6, IdleSpeed = 0.4;
    /// <summary>Pausado por mais que isto, o mar para de vez (poupa processador).</summary>
    public const double IdleLimitSeconds = 120;

    double _speed = IdleSpeed, _idle;

    public double Time { get; private set; }
    /// <summary>0 = pausada, 1 = tocando.</summary>
    public double Energy { get; private set; }

    /// <summary>Avança dt segundos. Devolve false quando as ondas já pararam e não há mais o que animar.</summary>
    public bool Step(double dt, bool playing)
    {
        Energy += ((playing ? 1 : 0) - Energy) * Ease(dt, playing ? AttackSeconds : DecaySeconds);
        _idle = playing ? 0 : _idle + dt;
        double target = playing ? 1 : _idle < IdleLimitSeconds ? IdleSpeed : 0;
        _speed += (target - _speed) * Ease(dt, 1);
        Time += dt * _speed;
        return playing || _idle < IdleLimitSeconds || _speed > 0.01;
    }

    static double Ease(double dt, double tau) => 1 - Math.Exp(-dt / tau);
}
