using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Onda.Core;
using Track = Onda.Core.Track;

namespace Onda;

// Visual estilo player moderno: seções da busca, filtro da biblioteca e menu "mais" da playlist.
public partial class MainWindow
{
    /// <summary>Mostra "Melhor resultado", "Playlists" e "Músicas" conforme o que a busca trouxe.</summary>
    void UpdateSearchSections()
    {
        bool opened = _resultsStatus != null;          // dentro de uma playlist do YouTube: só a lista
        var first = opened ? null : Results.OfType<Track>().FirstOrDefault();
        TopResultGrid.DataContext = first;
        TopResultBox.Visibility = first != null ? Visibility.Visible : Visibility.Collapsed;
        SearchPlBox.Visibility = !opened && PlaylistResults.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchSongsTitle.Visibility = !opened && first != null ? Visibility.Visible : Visibility.Collapsed;
    }

    void TopResult_Click(object sender, RoutedEventArgs e)
    {
        if (TopResultGrid.DataContext is Track t) PlayFrom(ResultsList, t);
    }

    void SearchPl_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button b || b.DataContext is not YouTubePlaylist p) return;
        e.Handled = true;
        _ = OpenYouTubePlaylistAsync(p);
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
