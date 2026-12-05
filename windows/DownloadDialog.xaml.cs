using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Onda.Core;

namespace Onda;

public partial class DownloadDialog : Window
{
    readonly IList<Track> _tracks;
    readonly CancellationTokenSource _cts = new();
    FormatInfo? _formats;
    bool _ready;

    public DownloadRequest? Result { get; private set; }

    static readonly int[] DefaultHeights = { 2160, 1440, 1080, 720, 480, 360 };

    public DownloadDialog(IList<Track> tracks)
    {
        _tracks = tracks;
        InitializeComponent();
        SourceInitialized += (_, _) => Native.DarkTitleBar(this);
        Closed += (_, _) => _cts.Cancel();

        var s = AppSettings.Current;
        HeadTb.Text = tracks.Count == 1 ? tracks[0].Title : $"{tracks.Count} faixas";
        SubTb.Text = tracks.Count == 1 ? tracks[0].Channel : "As mesmas opções serão aplicadas a todas.";
        FolderTb.Text = s.DownloadDir;
        (s.DlVideo ? RbVideo : RbAudio).IsChecked = true;
        _ready = true;
        FillFormats();
        if (tracks.Count == 1) _ = DetectAsync(tracks[0]);
    }

    static void Fill(ComboBox cb, IEnumerable<(string Text, object Value)> items, Func<object, bool> pick)
    {
        cb.Items.Clear();
        int sel = 0, i = 0;
        foreach (var (text, value) in items)
        {
            cb.Items.Add(new ComboBoxItem { Content = text, Tag = value });
            if (pick(value)) sel = i;
            i++;
        }
        cb.SelectedIndex = sel;
    }

    static object? Val(ComboBox cb) => (cb.SelectedItem as ComboBoxItem)?.Tag;

    void FillFormats()
    {
        var s = AppSettings.Current;
        if (RbAudio.IsChecked == true)
            Fill(FmtCb, new (string, object)[]
            {
                ("Original (melhor qualidade, sem conversão)", "original"),
                ("MP3", "mp3"), ("M4A (AAC)", "m4a"), ("FLAC (sem perdas)", "flac"), ("WAV", "wav"), ("Opus", "opus")
            }, v => (string)v == s.DlAudioFormat);
        else
            Fill(FmtCb, new (string, object)[] { ("MP4 (compatível)", "mp4"), ("MKV", "mkv"), ("WebM", "webm") }, v => (string)v == s.DlContainer);
        FillQuality();
    }

    void FillQuality()
    {
        var s = AppSettings.Current;
        var fmt = Val(FmtCb) as string ?? "";
        if (RbAudio.IsChecked == true)
        {
            QualLabel.Text = "Taxa de bits";
            if (fmt is "mp3" or "m4a")
            {
                QualCb.IsEnabled = true;
                Fill(QualCb, new (string, object)[] { ("Melhor (VBR)", 0), ("320 kbps", 320), ("256 kbps", 256), ("192 kbps", 192), ("128 kbps", 128) }, v => (int)v == s.DlAudioKbps);
            }
            else
            {
                Fill(QualCb, new (string, object)[] { (fmt == "original" ? "Máxima (arquivo original)" : "Máxima", 0) }, _ => true);
                QualCb.IsEnabled = false;
            }
            HintTb.Text = fmt switch
            {
                "original" => "Salva o áudio exatamente como a fonte de áudio entrega (Opus ou AAC), sem reconverter: é a melhor qualidade possível." + DetectedText(),
                "mp3" or "m4a" => "Converter não melhora o original (a fonte de áudio usa cerca de 128–160 kbps); a taxa escolhida só define o limite da conversão.",
                "flac" or "wav" => "Sem novas perdas a partir do áudio original. Os arquivos ficam bem maiores.",
                _ => "Converte o áudio para Opus (OGG)."
            };
        }
        else
        {
            QualLabel.Text = "Resolução";
            QualCb.IsEnabled = true;
            var heights = _formats is { Heights.Count: > 0 } ? _formats.Heights : DefaultHeights;
            var items = new List<(string, object)> { ("Melhor disponível", 0) };
            items.AddRange(heights.Select(h => ($"{h}p", (object)h)));
            Fill(QualCb, items, v => (int)v == s.DlHeight);
            HintTb.Text = "1440p/4K usam VP9/AV1. Se o arquivo não abrir no seu player, escolha MKV." +
                          (_formats == null && _tracks.Count == 1 ? " Detectando resoluções disponíveis…" : "");
        }
    }

    string DetectedText() =>
        _formats is { BestAudioKbps: > 0 } f ? $" Detectado neste vídeo: {f.BestAudioCodec} ~{f.BestAudioKbps:0} kbps." : "";

    async System.Threading.Tasks.Task DetectAsync(Track t)
    {
        try
        {
            var f = await YtDlp.GetFormatsAsync(t.Url, _cts.Token);
            _formats = f;
            FillQuality();
        }
        catch { /* sem detecção: usa a lista padrão */ }
    }

    void Kind_Changed(object sender, RoutedEventArgs e) { if (_ready) FillFormats(); }
    void Fmt_Changed(object sender, SelectionChangedEventArgs e) { if (_ready && FmtCb.SelectedItem != null) FillQuality(); }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Escolha a pasta de destino", InitialDirectory = FolderTb.Text };
        if (dlg.ShowDialog(this) == true) FolderTb.Text = dlg.FolderName;
    }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        var folder = FolderTb.Text.Trim();
        if (folder.Length == 0) { MessageBox.Show(this, "Escolha uma pasta de destino.", "Onda"); return; }
        var s = AppSettings.Current;
        var video = RbVideo.IsChecked == true;
        var fmt = Val(FmtCb) as string ?? (video ? "mp4" : "original");
        var q = Val(QualCb) is int i ? i : 0;
        Result = new DownloadRequest
        {
            Video = video, Folder = folder,
            AudioFormat = video ? "original" : fmt,
            AudioKbps = video ? 0 : q,
            Container = video ? fmt : "mp4",
            Height = video ? q : 0
        };
        s.DlVideo = video; s.DownloadDir = folder;
        if (video) { s.DlContainer = fmt; s.DlHeight = q; } else { s.DlAudioFormat = fmt; s.DlAudioKbps = q; }
        s.Save();
        DialogResult = true;
    }
}
