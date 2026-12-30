using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Onda.Core;

namespace Onda;

// Visual de ondas: intensidade, cabeçalho comum das telas, janela estreita e atalhos de teclado.
public partial class MainWindow
{
    /// <summary>Abaixo desta largura a barra lateral vira um trilho só de ícones.</summary>
    const double CompactWidth = 1016;

    string _view = "home";
    bool _compact;
    bool _keyboardNav;   // o foco está sendo movido pelo teclado (e não por um clique)

    void InitSea()
    {
        // Em telas pequenas (ex.: 1366 x 768) a janela padrão não caberia.
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width - 40));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 40));
        SizeChanged += (_, e) => { if (e.WidthChanged) UpdateCompact(); };
        App.Library.Playlists.CollectionChanged += OnLibraryChanged;
        App.Library.Favorites.CollectionChanged += OnLibraryChanged;
        Closed += (_, _) =>
        {
            App.Library.Playlists.CollectionChanged -= OnLibraryChanged;
            App.Library.Favorites.CollectionChanged -= OnLibraryChanged;
        };
        foreach (var empty in Empties) empty.IsVisibleChanged += (_, _) => UpdateSeaBack();
        ApplyLook();
        UpdateCompact();
    }

    // ======================================================== Intensidade

    /// <summary>Calmo: painéis sólidos. Oceano: painéis translúcidos sobre o mar.</summary>
    void ApplyLook()
    {
        bool ocean = WaveEngine.IsOcean;
        static Brush Solid(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
        Resources["PanelBg"] = ocean ? Solid(0xA6, 0x07, 0x0D, 0x14) : Solid(0xFF, 0x0F, 0x14, 0x1C);
        Resources["ContentBg"] = ocean ? Solid(0x66, 0x07, 0x0D, 0x14) : Solid(0xFF, 0x0A, 0x0E, 0x14);
        Resources["BarBg"] = ocean ? Solid(0xA6, 0x07, 0x0D, 0x14) : Solid(0xFF, 0x0B, 0x10, 0x17);
        RootGrid.Background = (Brush)FindResource(ocean ? "OceanBackground" : "Bg0");
        UpdateSeaBack();
        WaveEngine.LookChanged();
    }

    /// <summary>Mar atrás das telas: sempre no Oceano; no Calmo, só quando a tela está vazia.</summary>
    void UpdateSeaBack() =>
        SeaBack.Visibility = !_nowOpen && (WaveEngine.IsOcean || Empties.Any(e => e.IsVisible)) ? Visibility.Visible : Visibility.Collapsed;

    ContentControl[] Empties => new[] { HomeEmpty, SearchEmpty, LibEmpty, FavEmpty, PlEmpty, DlEmpty };

    // O Border arredondado não corta o que está dentro dele; as ondas vazariam pelos cantos.
    void ContentCard_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ContentCard.Clip = new RectangleGeometry(new Rect(e.NewSize), 9, 9);

    // ======================================================== Cabeçalho

    void ShowHeader(string view)
    {
        _view = view;
        // Favoritos e playlists têm capa e ondas próprias.
        SeaHeader.Visibility = view is "favorites" or "playlist" ? Visibility.Collapsed : Visibility.Visible;
        RefreshHeader();
    }

    void RefreshHeader()
    {
        static string Count(int n, string one, string many) => n + " " + (n == 1 ? one : many);
        int favs = App.Library.Favorites.Count, pls = App.Library.Playlists.Count;
        (HeaderTitle.Text, HeaderSub.Text) = _view switch
        {
            "home" => (Greeting(), "O mar está calmo hoje" + (favs > 0 ? " · " + Count(favs, "favorito", "favoritos") : "")),
            "search" => ("Buscar", "Música, artista, playlist ou link · resultados da fonte de áudio"),
            "library" => ("Biblioteca", Count(favs, "favorito", "favoritos") + " · " + Count(pls, "playlist", "playlists") + " · tudo salvo neste computador"),
            "downloads" => ("Downloads", App.Downloads.ActiveCount is var n and > 0 ? Count(n, "download em andamento", "downloads em andamento") : "Áudio e vídeo salvos na sua pasta"),
            "settings" => ("Configurações", "Aparência, biblioteca, reprodução e sistema"),
            _ => ("", "")
        };
        var action = _view switch
        {
            "home" when favs > 0 => "Tocar favoritos",
            "library" => "Nova playlist",
            "downloads" when App.Downloads.Jobs.Any(j => j.IsFinished) => "Limpar concluídos",
            _ => null
        };
        HeaderAction.Content = action;
        HeaderAction.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
        ScreenName.Text = _nowOpen ? "Tocando agora" : _view switch
        {
            "home" => "Início",
            "favorites" => "Favoritos",
            "playlist" => "Playlist",
            _ => HeaderTitle.Text
        };
    }

    static string Greeting()
    {
        int h = DateTime.Now.Hour;
        return h >= 5 && h < 12 ? "Bom dia" : h >= 12 && h < 18 ? "Boa tarde" : "Boa noite";
    }

    void HeaderAction_Click(object sender, RoutedEventArgs e)
    {
        switch (_view)
        {
            case "home": FavPlay_Click(sender, e); break;
            case "library": NewPlaylist_Click(sender, e); break;
            case "downloads": ClearDl_Click(sender, e); RefreshJobs(); break;
        }
    }

    // ======================================================== Janela estreita

    void UpdateCompact()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        _compact = w < CompactWidth;
        SideCol.Width = new GridLength(_compact ? 84 : 252);
        var wide = _compact ? Visibility.Collapsed : Visibility.Visible;
        LibPanel.Visibility = TrayHint.Visibility = UpdateNoticeText.Visibility = wide;
        foreach (var nav in new[] { NavHome, NavSearch, NavLib, NavSet })
        {
            var parts = (StackPanel)nav.Content;
            parts.Children[1].Visibility = wide;
            parts.Margin = new Thickness(_compact ? 6 : 0, 0, 0, 0);
        }
        SeaHeader.Height = _compact ? 96 : 112;
        NowCover.Width = NowCover.Height = _compact ? 220 : 300;

        Grid.SetColumn(SetRight, _compact ? 0 : 1);
        Grid.SetRow(SetRight, _compact ? 1 : 0);
        SetCol2.Width = _compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        SetLeft.Margin = new Thickness(0, 0, _compact ? 0 : 14, 0);
    }

    // ======================================================== Atalhos

    /// <summary>Ctrl+1..4 trocam de tela, "/" vai para a busca, Esc volta, Espaço toca ou pausa.</summary>
    bool HandleShortcut(Key key)
    {
        var focus = Keyboard.FocusedElement;
        bool typing = focus is TextBox { IsReadOnly: false };
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            var nav = key switch
            {
                Key.D1 or Key.NumPad1 => NavHome,
                Key.D2 or Key.NumPad2 => NavSearch,
                Key.D3 or Key.NumPad3 => NavLib,
                Key.D4 or Key.NumPad4 => NavSet,
                _ => null
            };
            if (nav == null) return false;
            nav.IsChecked = true;
            CloseNow();
            return true;
        }
        if (Keyboard.Modifiers != ModifierKeys.None) return false;
        if (key == Key.Escape)
        {
            if (_nowOpen) { CloseNow(); return true; }
            if (!ReferenceEquals(focus, SearchBox)) return false;
            SearchBox.Clear();
            Keyboard.ClearFocus();
            return true;
        }
        if (typing || focus is ComboBox or ComboBoxItem) return false;
        if (key != Key.Space) return false;
        // Com o Tab, Espaço aciona o botão focado; depois de um clique, continua sendo tocar/pausar.
        if (_keyboardNav && focus is ButtonBase) return false;
        _p.Toggle();
        return true;
    }

    // "/" pelo texto digitado, porque a tecla muda de lugar conforme o teclado.
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (e.Text != "/" || Keyboard.FocusedElement is TextBox { IsReadOnly: false }) return;
        e.Handled = true;
        NavSearch.IsChecked = true;
        CloseNow();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
