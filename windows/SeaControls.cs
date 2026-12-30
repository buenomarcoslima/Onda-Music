using System;
using System.Windows;
using System.Windows.Controls;

namespace Onda;

/// <summary>Grade de cartões que muda o número de colunas (2 a 6) conforme a largura.</summary>
public sealed class CardGrid : Panel
{
    const double Target = 185, Gap = 6;
    int _cols = 1;
    double _cell, _row;

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? Target * 5 : available.Width;
        _cols = Math.Clamp((int)((w + Gap) / Target), 2, 6);
        _cell = Math.Max(0, (w - Gap * (_cols - 1)) / _cols);
        _row = 0;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(_cell, double.PositiveInfinity));
            _row = Math.Max(_row, c.DesiredSize.Height);
        }
        int rows = (InternalChildren.Count + _cols - 1) / _cols;
        return new Size(w, rows * _row + Math.Max(0, rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (int i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i % _cols * (_cell + Gap), i / _cols * (_row + Gap), _cell, _row));
        return final;
    }
}

/// <summary>Item das Configurações: ícone, título e explicação, com o controle à direita (ou embaixo, se Stacked).</summary>
public sealed class SettingRow : ContentControl
{
    static DependencyProperty Reg(string name, Type type, object? def) =>
        DependencyProperty.Register(name, type, typeof(SettingRow), new PropertyMetadata(def));

    public static readonly DependencyProperty GlyphProperty = Reg(nameof(Glyph), typeof(string), "");
    public static readonly DependencyProperty TitleProperty = Reg(nameof(Title), typeof(string), "");
    public static readonly DependencyProperty DescriptionProperty = Reg(nameof(Description), typeof(string), "");
    public static readonly DependencyProperty StackedProperty = Reg(nameof(Stacked), typeof(bool), false);

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public bool Stacked { get => (bool)GetValue(StackedProperty); set => SetValue(StackedProperty, value); }
}
