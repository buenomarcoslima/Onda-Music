using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Onda;

/// <summary>Pequenos diálogos escuros (nome de playlist, escolher playlist).</summary>
static class Dialogs
{
    internal static Brush R(string key) => (Brush)Application.Current.FindResource(key);

    internal static Window Make(Window owner, string title, double width)
    {
        var w = new Window
        {
            Title = title, Width = width, SizeToContent = SizeToContent.Height, Icon = owner.Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = owner,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Background = R("Bg0"), Foreground = R("Text"),
            FontFamily = (FontFamily)Application.Current.FindResource("UiFont"), FontSize = 14,
            UseLayoutRounding = true
        };
        w.SourceInitialized += (_, _) => Native.DarkTitleBar(w);
        return w;
    }

    static StackPanel Buttons(Window w, string okText, Action onOk, out Button ok)
    {
        var cancel = new Button { Content = "Cancelar", Style = (Style)Application.Current.FindResource("GhostButton"), IsCancel = true };
        ok = new Button { Content = okText, Style = (Style)Application.Current.FindResource("PrimaryButton"), IsDefault = true, Margin = new Thickness(10, 0, 0, 0) };
        ok.Click += (_, _) => onOk();
        var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        sp.Children.Add(cancel); sp.Children.Add(ok);
        return sp;
    }

    public static string? Prompt(Window owner, string title, string label, string initial = "")
    {
        var w = Make(owner, title, 420);
        var tb = new TextBox { Text = initial, MaxLength = 80 };
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        root.Children.Add(new TextBlock { Text = label, Foreground = R("Muted"), Margin = new Thickness(0, 0, 0, 8) });
        root.Children.Add(tb);
        string? result = null;
        root.Children.Add(Buttons(w, "OK", () => { if (!string.IsNullOrWhiteSpace(tb.Text)) { result = tb.Text.Trim(); w.DialogResult = true; } }, out _));
        w.Content = root;
        w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        return w.ShowDialog() == true ? result : null;
    }

    /// <summary>Devolve o índice escolhido ou -1.</summary>
    public static int Pick(Window owner, string title, IList<string> items)
    {
        var w = Make(owner, title, 400);
        var lb = new ListBox { MaxHeight = 300, MinHeight = 60 };
        foreach (var it in items) lb.Items.Add(new TextBlock { Text = it, Margin = new Thickness(6), TextTrimming = TextTrimming.CharacterEllipsis });
        lb.SelectedIndex = items.Count > 0 ? 0 : -1;
        int result = -1;
        void Ok() { if (lb.SelectedIndex >= 0) { result = lb.SelectedIndex; w.DialogResult = true; } }
        lb.MouseDoubleClick += (_, e) => { if (lb.SelectedIndex >= 0 && e.OriginalSource is DependencyObject) Ok(); };
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        root.Children.Add(lb);
        root.Children.Add(Buttons(w, "Escolher", Ok, out _));
        w.Content = root;
        return w.ShowDialog() == true ? result : -1;
    }
}
