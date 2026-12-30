using Onda.Core;
using Xunit;

namespace Onda.Tests;

/// <summary>Movimento das ondas (mesmos casos do WavesTest do Android) e ajustes do visual novo.</summary>
public class WaveTests
{
    static bool Advance(WaveClock c, double seconds, bool playing, double dt = 1.0 / 30)
    {
        bool more = true;
        for (int i = 0; i < (int)Math.Round(seconds / dt); i++) more = c.Step(dt, playing);
        return more;
    }

    [Fact]
    public void CurvaEmendaNoFimDaVolta()
    {
        foreach (var phase in new[] { 0, 1.7, 3.1, 4.6 })
            Assert.Equal(WaveMath.Curve(0, phase), WaveMath.Curve(1, phase), 9);
    }

    [Fact]
    public void DeslocamentoNuncaMostraABordaNemDepoisDeHoras()
    {
        foreach (var speed in new[] { -1.3, -0.7, 0.95, 1.7 })
            for (int i = 0; i < 4; i++)
                for (double t = 0; t < 36_000; t += 7.3)
                    Assert.InRange(WaveMath.Offset(i, speed, t), -1, -double.Epsilon);
    }

    [Fact]
    public void TocarSobeDepressaEPausarBaixaDevagar()
    {
        var c = new WaveClock();
        Advance(c, 0.22, true, 0.01);
        Assert.Equal(0.63, c.Energy, 0.04);
        Advance(c, 3, true);
        Assert.Equal(1, c.Energy, 0.01);
        Advance(c, 0.6, false, 0.01);
        Assert.Equal(0.37, c.Energy, 0.04);
    }

    [Fact]
    public void PausadaContinuaDevagarEDepoisDeUmTempoPara()
    {
        var c = new WaveClock();
        Advance(c, 5, true);
        Assert.True(Advance(c, 10, false));
        double before = c.Time;
        Advance(c, 10, false);
        Assert.Equal(10 * WaveClock.IdleSpeed, c.Time - before, 0.1);
        Assert.False(Advance(c, WaveClock.IdleLimitSeconds, false));
        Assert.True(c.Step(1.0 / 30, true));
    }

    [Fact]
    public void BuscasRecentesNaoRepetemEFicamNoLimite()
    {
        var s = new AppSettings();
        for (int i = 0; i < 12; i++) s.RememberSearch("busca " + i);
        Assert.Equal(AppSettings.RecentSearchCount, s.RecentSearches.Count);
        s.RememberSearch("BUSCA 9");
        Assert.Equal("BUSCA 9", s.RecentSearches[0]);
        Assert.Single(s.RecentSearches, q => q.Equals("busca 9", StringComparison.OrdinalIgnoreCase));
    }
}
