using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using Onda.Core;
using Track = Onda.Core.Track;

namespace Onda;

// Seções da busca, aba Biblioteca, filtro da lateral e menu "mais" da playlist.
public partial class MainWindow
{
    bool _searching;
    static bool _noResults;

    /// <summary>Mostra "Melhor resultado", "Playlists" e "Músicas" conforme o que a busca trouxe.</summary>
    void UpdateSearchSections()
    {
        bool opened = _resultsStatus != null;          // dentro de uma playlist online: só a lista
        var first = opened ? null : Results.OfType<Track>().FirstOrDefault();
        TopResultGrid.DataContext = first;
        TopResultBox.Visibility = first != null ? Visibility.Visible : Visibility.Collapsed;
        SearchPlBox.Visibility = !opened && PlaylistResults.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchSongsTitle.Visibility = !opened && first != null ? Visibility.Visible : Visibility.Collapsed;
        bool blank = !_searching && !opened && Results.Count == 0 && PlaylistResults.Count == 0;
        SearchEmpty.Visibility = blank && _noResults ? Visibility.Visible : Visibility.Collapsed;
        var recent = AppSettings.Current.RecentSearches;
        RecentList.ItemsSource = recent.ToList();
        RecentBox.Visibility = blank && recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Linhas cinza pulsando enquanto a busca carrega (paradas com "Reduzir movimento").</summary>
    void SetSearching(bool on)
    {
        _searching = on;
        SearchLoading.ItemsSource = on ? new int[6] : null;
        SearchLoading.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var pulse = new DoubleAnimation(0.45, 1, TimeSpan.FromSeconds(1.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(pulse, 20);
        SearchLoading.BeginAnimation(OpacityProperty, on && !WaveEngine.Still ? pulse : null);
        UpdateSearchSections();
    }

    void Recent_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { DataContext: string q }) return;
        SearchBox.Text = q;
        _ = DoSearchAsync();
    }

    void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.RecentSearches.Clear();
        AppSettings.Current.Save();
        UpdateSearchSections();
    }

    // ======================================================== Aba Biblioteca

    void LibTab_Changed(object sender, RoutedEventArgs e) { if (_ready) RefreshLibrary(); }

    void RefreshLibrary()
    {
        LibCards.ItemsSource = App.Library.Playlists;
        bool cards = LibTabPl.IsChecked == true, history = LibTabHist.IsChecked == true;
        if (!cards) LibTracks.ItemsSource = history ? History.Recent.ToList() : AllTracks();
        bool empty = cards ? App.Library.Playlists.Count == 0 : LibTracks.Items.Count == 0;
        LibCardsBox.Visibility = cards && !empty ? Visibility.Visible : Visibility.Collapsed;
        LibTracks.Visibility = !cards && !empty ? Visibility.Visible : Visibility.Collapsed;
        LibEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        LibEmpty.Content = cards ? "Nenhuma playlist ainda. Crie uma em Nova playlist."
            : history ? "O que você ouvir por mais de 30 segundos aparece aqui."
            : "Favorite uma música ou monte uma playlist para vê-la aqui.";
        RefreshHeader();
    }

    /// <summary>Favoritos e faixas das playlists, sem repetir.</summary>
    static List<Track> AllTracks() =>
        App.Library.Favorites.Concat(App.Library.Playlists.SelectMany(p => p.Tracks)).DistinctBy(t => t.Id).ToList();

    void OnLibraryChanged(object? s, NotifyCollectionChangedEventArgs e) { if (_view == "library") RefreshLibrary(); }

    void LibFavTile_Click(object sender, RoutedEventArgs e) => NavFav.IsChecked = true;
    void LibDlTile_Click(object sender, RoutedEventArgs e) => NavDl.IsChecked = true;

    void OpenPlaylist(Playlist pl)
    {
        if (ReferenceEquals(PlaylistList.SelectedItem, pl)) SelectPlaylist(pl);
        else PlaylistList.SelectedItem = pl;
    }

    void TopResult_Click(object sender, RoutedEventArgs e)
    {
        if (TopResultGrid.DataContext is Track t) PlayFrom(ResultsList, t);
    }

    void SearchPl_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button b || b.DataContext is not OnlinePlaylist p) return;
        e.Handled = true;
        _ = OpenOnlinePlaylistAsync(p);
    }

    void LibFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || LibSpecial == null) return;
        LibSpecial.Visibility = LibPl.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    void PlMore_Click(object sender, RoutedEventArgs e)
    {
        if (_curPl == null || sender is not Button b) return;
        var cm = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
        void Item(string glyph, string header, Action a) { var m = new MenuItem { Header = header, Icon = glyph }; m.Click += (_, _) => a(); cm.Items.Add(m); }
        Item("", "Renomear", () => PlRename_Click(this, new RoutedEventArgs()));
        cm.Items.Add(new Separator());
        Item("", "Excluir playlist", () => PlDelete_Click(this, new RoutedEventArgs()));
        cm.IsOpen = true;
    }
}
