using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Onda.Core;

namespace Onda;

/// <summary>Diálogo "Nova versão do Onda": notas, "Atualizar agora" e (se não for obrigatória) "Depois".</summary>
static class UpdateDialog
{
    static bool _open;

    public static void Show(Window owner)
    {
        var up = AppUpdates.Current;
        if (_open || up.Info is not UpdateInfo info) return;
        _open = true;
        try { Run(owner, up, info); }
        finally { _open = false; }
    }

    /// <summary>Notas em Markdown simples viram texto: tira #, * e crases.</summary>
    static string PlainNotes(string notes)
    {
        var text = Regex.Replace(notes ?? "", @"^\s*#+\s*", "", RegexOptions.Multiline);
        text = Regex.Replace(text, @"^\s*[-*]\s+", "• ", RegexOptions.Multiline);
        return text.Replace("**", "").Replace("`", "").Trim();
    }

    static void Run(Window owner, AppUpdates up, UpdateInfo info)
    {
        bool mandatory = up.IsMandatory;
        var w = Dialogs.Make(owner, "Atualização do Onda", 480);
        var cts = new CancellationTokenSource();
        bool working = false, chose = false;

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        root.Children.Add(new TextBlock
        {
            Text = "Nova versão do Onda: " + info.Version, FontSize = 17, FontWeight = FontWeights.SemiBold
        });
        root.Children.Add(new TextBlock
        {
            Text = "Você está usando a versão " + AppUpdates.InstalledVersion.ToString(3) + ".",
            Foreground = Dialogs.R("Muted"), Margin = new Thickness(0, 4, 0, 0)
        });
        if (mandatory)
            root.Children.Add(new TextBlock
            {
                Text = "Esta atualização é necessária: a sua versão não é mais compatível.",
                Foreground = Dialogs.R("Coral"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0)
            });
        var notes = PlainNotes(info.Notes);
        if (notes.Length > 0)
            root.Children.Add(new Border
            {
                Background = Dialogs.R("Bg2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 14, 0, 0),
                Child = new ScrollViewer
                {
                    MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = new TextBlock { Text = notes, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 10, 14, 10) }
                }
            });

        var status = new TextBlock { Foreground = Dialogs.R("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        var bar = new ProgressBar { Style = (Style)Application.Current.FindResource("ThinProgress"), Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        root.Children.Add(status);
        root.Children.Add(bar);

        var later = new Button { Content = "Depois", Style = (Style)Application.Current.FindResource("GhostButton"), IsCancel = true };
        var update = new Button
        {
            Content = up.CanInstall ? "Atualizar agora" : "Abrir página da versão",
            Style = (Style)Application.Current.FindResource("PrimaryButton"), IsDefault = true, Margin = new Thickness(10, 0, 0, 0)
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        if (!mandatory) buttons.Children.Add(later);
        buttons.Children.Add(update);
        root.Children.Add(buttons);
        w.Content = root;

        void Say(string text, bool error = false)
        {
            status.Text = text;
            status.Foreground = Dialogs.R(error ? "Coral" : "Muted");
            status.Visibility = Visibility.Visible;
        }

        void OpenPage()
        {
            try { Process.Start(new ProcessStartInfo(info.PageUrl) { UseShellExecute = true }); }
            catch (Exception ex) { Say("Não foi possível abrir a página: " + ex.Message, true); }
        }

        later.Click += (_, _) => { chose = true; up.Snooze(); w.Close(); };
        update.Click += async (_, _) =>
        {
            if (working) return;
            if (!up.CanInstall || update.Content as string == "Abrir página da versão") { OpenPage(); return; }
            if (AppUpdates.InstallProblem() is string problem)
            {
                Say(problem, true);
                update.Content = "Abrir página da versão";
                return;
            }
            working = true;
            update.IsEnabled = later.IsEnabled = false;
            bar.Value = 0; bar.IsIndeterminate = true; bar.Visibility = Visibility.Visible;
            Say("Baixando a nova versão…");
            try
            {
                var file = await up.DownloadAsync(new Progress<double>(p => { bar.IsIndeterminate = false; bar.Value = p; }), cts.Token);
                Say("Download conferido. Reiniciando o Onda…");
                AppUpdates.StartSwap(file);
                chose = true;
                App.ExitApp();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                AppPaths.Log("Atualização: " + ex);
                bar.Visibility = Visibility.Collapsed;
                Say(ex is System.IO.InvalidDataException ? ex.Message : "Não foi possível baixar a atualização: " + ex.Message, true);
                update.Content = "Tentar de novo";
                update.IsEnabled = later.IsEnabled = true;
            }
            finally { working = false; }
        };
        w.Closing += (_, _) =>
        {
            cts.Cancel();
            // Fechar no X equivale a "Depois" (a obrigatória volta a aparecer na próxima abertura).
            if (!chose && !mandatory) up.Snooze();
        };
        w.Loaded += (_, _) => update.Focus();
        w.ShowDialog();
    }
}
