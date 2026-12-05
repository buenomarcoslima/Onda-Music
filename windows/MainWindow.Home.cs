using System;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Onda.Core;
using Track = Onda.Core.Track;

namespace Onda;

// Aba Início (saudação, atalhos, "Tocou recentemente", "Sua semana", "Redescubra" e "Suas playlists").
public partial class MainWindow
{
    void InitHome()
    {
        HomeRecent.ItemsSource = History.Recent;
        HomePlaylists.ItemsSource = App.Library.Playlists;
        History.Recent.CollectionChanged += OnHomeSourcesChanged;
        App.Library.Playlists.CollectionChanged += OnHomeSourcesChanged;
        App.Library.Favorites.CollectionChanged += OnHomeSourcesChanged;
        History.Changed += OnHistoryChanged;
        HomeShortcuts.SizeChanged += (_, _) => UpdateShortcutColumns();
    }

    void DisposeHome()
    {
        History.Recent.CollectionChanged -= OnHomeSourcesChanged;
        App.Library.Playlists.CollectionChanged -= OnHomeSourcesChanged;
        App.Library.Favorites.CollectionChanged -= OnHomeSourcesChanged;
        History.Changed -= OnHistoryChanged;
    }

    void OnHistoryChanged()
    {
        if (ViewHome.Visibility == Visibility.Visible) RefreshHome();
    }

    void OnHomeSourcesChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (ViewHome.Visibility == Visibility.Visible) RefreshHome();
    }

    void RefreshHome()
    {
        int h = DateTime.Now.Hour;
        HomeGreeting.Text = h >= 5 && h < 12 ? "Bom dia" : h >= 12 && h < 18 ? "Boa tarde" : "Boa noite";

        BuildShortcuts();

        bool hasRecent = History.Recent.Count > 0;
        bool hasPlaylists = App.Library.Playlists.Count > 0;
        HomeRecentBox.Visibility = hasRecent ? Visibility.Visible : Visibility.Collapsed;

        // Tudo calculado aqui mesmo, a partir do histórico local.
        var week = History.WeekTop();
        HomeWeek.ItemsSource = week;
        HomeWeekBox.Visibility = week.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var again = History.Rediscover(App.Library.BuildDoc().Favorites);
        HomeRediscover.ItemsSource = again;
        HomeRediscoverBox.Visibility = again.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HomePlaylistsBox.Visibility = hasPlaylists ? Visibility.Visible : Visibility.Collapsed;
        HomeEmpty.Visibility = !hasRecent && !hasPlaylists && App.Library.Favorites.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    void BuildShortcuts()
    {
        HomeShortcuts.Children.Clear();
        HomeShortcuts.Children.Add(MakeTile("Favoritos", null, "\uEB52", () => NavFav.IsChecked = true));
        foreach (var pl in App.Library.Playlists.Take(7))
        {
            var p = pl;
            HomeShortcuts.Children.Add(MakeTile(null, p, null, () => PlaylistList.SelectedItem = p));
        }
        UpdateShortcutColumns();
    }

    void UpdateShortcutColumns()
    {
        double w = HomeShortcuts.ActualWidth;
        if (w <= 0) w = Math.Max(0, ViewHome.ActualWidth - 48);
        int cols = (int)Math.Clamp(Math.Floor(w / 240), 2, 4);
        if (HomeShortcuts.Columns != cols) HomeShortcuts.Columns = cols;
    }

    Button MakeTile(string? title, Playlist? pl, string? glyph, Action click)
    {
        var iconFont = (FontFamily)FindResource("IconFont");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var cover = new Grid
        {
            Width = 56, Height = 56,
            Background = (Brush)FindResource(glyph != null ? "Accent" : "Bg3"),
            // arredonda só os cantos da esquerda (o retângulo é mais largo que a capa)
            Clip = new RectangleGeometry(new Rect(0, 0, 66, 56), 6, 6)
        };
        if (glyph != null)
        {
            cover.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = iconFont, FontSize = 22, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
        }
        else
        {
            cover.Children.Add(new TextBlock
            {
                Text = "\uE93F", FontFamily = iconFont, FontSize = 20, Foreground = (Brush)FindResource("Muted"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
            var img = new Image { Stretch = Stretch.UniformToFill };
            img.SetBinding(Image.SourceProperty, new Binding("CoverTrack.ThumbPath") { Source = pl, Converter = new PathToImageConverter() });
            cover.Children.Add(img);
        }
        grid.Children.Add(cover);

        var tb = new TextBlock
        {
            FontSize = 14, Foreground = (Brush)FindResource("Text"), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0)
        };
        if (pl != null) tb.SetBinding(TextBlock.TextProperty, new Binding("Name") { Source = pl });
        else tb.Text = title;
        Grid.SetColumn(tb, 1);
        grid.Children.Add(tb);

        var b = new Button { Style = (Style)FindResource("ShortcutTile"), Content = grid };
        b.Click += (_, _) => click();
        return b;
    }

    void Home_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button b) return;
        e.Handled = true;
        switch (b.DataContext)
        {
            case Track t:
                // A fila é a própria seção clicada (cópia: tocar reordena o histórico).
                var list = ((sender as ItemsControl)?.ItemsSource as System.Collections.Generic.IEnumerable<Track>)?.ToList() ?? History.Recent.ToList();
                _p.PlayQueue(list, Math.Max(0, list.FindIndex(x => x.Id == t.Id)));
                break;
            case Playlist pl:
                if (b.Tag as string == "playPlaylist")
                {
                    if (pl.Tracks.Count > 0) { _p.Shuffle = false; _p.PlayQueue(pl.Tracks.ToList(), 0); }
                }
                else PlaylistList.SelectedItem = pl;
                break;
        }
    }
}
