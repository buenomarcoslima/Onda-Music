using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Onda.Core;

namespace Onda;

// Tela "Tocando agora": capa grande, controles e as próximas da fila. Cobre as telas e esconde a barra do player.
public partial class MainWindow
{
    const int QueueShown = 100;
    bool _nowOpen, _coverSmall;

    void InitNow() => _p.QueueChanged += RefreshQueue;

    void DisposeNow() => _p.QueueChanged -= RefreshQueue;

    void OpenNow_Click(object sender, RoutedEventArgs e)
    {
        _nowOpen = true;
        Screens.Visibility = PlayerBar.Visibility = Visibility.Collapsed;
        UpdateSeaBack();
        NowView.Visibility = Visibility.Visible;
        UpdateNowUi();
        RefreshQueue();
        RefreshHeader();
        if (_keyboardNav) NowBack.Focus();
        if (!WaveEngine.Still) NowView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
    }

    void CloseNow_Click(object sender, RoutedEventArgs e) => CloseNow();

    void CloseNow()
    {
        if (!_nowOpen) return;
        _nowOpen = false;
        NowView.Visibility = Visibility.Collapsed;
        Screens.Visibility = PlayerBar.Visibility = Visibility.Visible;
        UpdateSeaBack();
        RefreshHeader();
        if (_keyboardNav) OpenNow.Focus();
    }

    void UpdateNowUi()
    {
        var t = _p.Current;
        NowTitle.Text = NpTitle.Text;
        NowArtist.Text = NpArtist.Text;
        NowStatus.Text = NpStatus.Text;
        NowStatus.Foreground = NpStatus.Foreground;
        NowStatus.Visibility = NpStatus.Visibility;
        NowPlay.Content = PlayBtn.Content;
        NowShuffle.Foreground = ShuffleBtn.Foreground;
        NowRepeat.Foreground = RepeatBtn.Foreground;
        NowRepeat.Content = RepeatBtn.Content;
        NowSeek.IsEnabled = SeekSlider.IsEnabled;
        NowDl.IsEnabled = NowAdd.IsEnabled = t != null;

        // A capa recua um pouco com a música pausada.
        bool small = t != null && !_p.IsPlaying;
        if (small == _coverSmall) return;
        _coverSmall = small;
        var a = new DoubleAnimation(small ? 0.96 : 1, TimeSpan.FromMilliseconds(WaveEngine.Still ? 0 : 360)) { EasingFunction = new CubicEase() };
        NowScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        NowScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    void RefreshQueue()
    {
        if (!_nowOpen) return;
        var next = _p.Upcoming(QueueShown);
        QueueList.ItemsSource = next;
        QueueCount.Text = next.Count == 0 ? "" : next.Count == 1 ? "1 FAIXA" : next.Count == QueueShown ? "PRÓXIMAS " + QueueShown : next.Count + " FAIXAS";
        QueueEmpty.Visibility = next.Count == 0 && _p.HasTrack ? Visibility.Visible : Visibility.Collapsed;
    }

    void Queue_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src && ItemsControl.ContainerFromElement(QueueList, src) is ListBoxItem item)
            _p.PlayUpcoming(QueueList.ItemContainerGenerator.IndexFromContainer(item));
    }

    void Queue_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || QueueList.SelectedIndex < 0) return;
        e.Handled = true;
        _p.PlayUpcoming(QueueList.SelectedIndex);
    }

    void NowDownload_Click(object sender, RoutedEventArgs e) { if (_p.Current is { } t) OpenDownload(new[] { t }); }
    void NowAdd_Click(object sender, RoutedEventArgs e) { if (_p.Current is { } t) AddToPlaylistFlow(t); }
}
