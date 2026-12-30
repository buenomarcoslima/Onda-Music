using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Onda.Core;
using Track = Onda.Core.Track;

namespace Onda;

public partial class MainWindow : Window
{
    // ======================================================== Exportar / Importar biblioteca

    void ExportLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar biblioteca do Onda",
            FileName = "Onda-biblioteca-" + DateTime.Now.ToString("yyyy-MM-dd") + ".json",
            Filter = "Biblioteca do Onda (*.json)|*.json", DefaultExt = ".json", AddExtension = true
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            App.Library.Export(dlg.FileName);
            LibInfo.Text = "Biblioteca exportada para " + dlg.FileName;
            ShowToast("Biblioteca exportada");
        }
        catch (Exception ex) { LibInfo.Text = "Não foi possível exportar: " + ex.Message; }
    }

    void ImportLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar biblioteca do Onda",
            Filter = "Biblioteca do Onda (*.json)|*.json|Todos os arquivos (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var s = App.Library.Import(dlg.FileName);
            LibInfo.Text = ImportText(s);
            ShowToast(s.Changed ? "Biblioteca importada" : "Nada novo para importar");
            UpdateFavEmpty();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Importar biblioteca: " + ex);
            LibInfo.Text = "Não foi possível importar: " + (ex is FormatException or System.Text.Json.JsonException
                ? "o arquivo não é uma biblioteca do Onda." : ex.Message);
        }
    }

    internal static string ImportText(MergeSummary s)
    {
        if (!s.Changed) return "Importação concluída: nada mudou, a biblioteca já estava em dia.";
        var parts = new List<string>();
        void Add(int n, string um, string varios) { if (n > 0) parts.Add(n + " " + (n == 1 ? um : varios)); }
        Add(s.FavoritesAdded, "favorito adicionado", "favoritos adicionados");
        Add(s.FavoritesRemoved, "favorito removido", "favoritos removidos");
        Add(s.PlaylistsAdded, "playlist adicionada", "playlists adicionadas");
        Add(s.PlaylistsRemoved, "playlist removida", "playlists removidas");
        Add(s.TracksAdded, "faixa adicionada às playlists", "faixas adicionadas às playlists");
        Add(s.TracksRemoved, "faixa removida das playlists", "faixas removidas das playlists");
        Add(s.PlaysAdded, "reprodução nova no histórico", "reproduções novas no histórico");
        return "Importação concluída: " + string.Join(", ", parts) + ".";
    }

    void SyncReceive_Click(object sender, RoutedEventArgs e) => AfterSync(SyncDialogs.Receive(this));

    void SyncSend_Click(object sender, RoutedEventArgs e) => AfterSync(SyncDialogs.Send(this));

    void AfterSync(string? summary)
    {
        if (summary == null) return;
        SyncInfo.Text = "Sincronizado. " + summary;
        ShowToast("Biblioteca sincronizada");
        UpdateFavEmpty();
    }

    async void CheckAppUpdate_Click(object sender, RoutedEventArgs e) => await AppUpdates.Current.CheckAsync();

    void OpenAppRelease_Click(object sender, RoutedEventArgs e) => UpdateDialog.Show(this);

    void IconCredit_Navigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { AppPaths.Log("Crédito do ícone: " + ex.Message); }
        e.Handled = true;
    }
    // Estado que sobrevive ao fechar/reabrir a janela (a janela é destruída para liberar RAM)
    static readonly ObservableCollection<object> Results = new();
    static readonly ObservableCollection<OnlinePlaylist> PlaylistResults = new();
    static string _lastQuery = "";
    static string _lastStatus = "Busque músicas, artistas ou cole um link de vídeo.";
    static List<Track>? _importTracks;
    static string? _importTitle;
    static string? _resultsStatus;

    readonly PlayerService _p = App.Player;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
    CancellationTokenSource? _searchCts;
    Playlist? _curPl;
    bool _ready, _navBusy, _seekUpdating, _volUpdating, _dragging, _settingsLoading;
    string? _coverPath;
    double _lastVol = 0.7;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.DarkTitleBar(this);

        ResultsList.ItemsSource = _resultsStatus != null ? _importTracks : Results;
        SearchPlaylists.ItemsSource = PlaylistResults;
        FavList.ItemsSource = App.Library.Favorites;
        PlaylistList.ItemsSource = App.Library.Playlists;
        JobList.ItemsSource = App.Downloads.Jobs;
        SearchBox.Text = _lastQuery;
        SearchStatus.Text = _lastStatus;
        ImportBtn.Visibility = _importTracks != null ? Visibility.Visible : Visibility.Collapsed;
        BackToResultsBtn.Visibility = _resultsStatus != null ? Visibility.Visible : Visibility.Collapsed;

        foreach (var seek in new[] { SeekSlider, NowSeek })
        {
            seek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _dragging = true));
            seek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
            {
                _dragging = false;
                _p.Seek(seek.Value);
            }));
        }

        _p.PropertyChanged += OnPlayerChanged;
        App.Setup.PropertyChanged += OnSetupChanged;
        App.Library.Favorites.CollectionChanged += OnFavsChanged;
        App.Downloads.Jobs.CollectionChanged += OnJobsChanged;
        _tick.Tick += (_, _) => SlowRefresh();
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        _tick.Start();

        Closed += (_, _) =>
        {
            _p.PropertyChanged -= OnPlayerChanged;
            App.Setup.PropertyChanged -= OnSetupChanged;
            App.Library.Favorites.CollectionChanged -= OnFavsChanged;
            App.Downloads.Jobs.CollectionChanged -= OnJobsChanged;
            DisposeHome();
            DisposeNow();
            _tick.Stop(); _toastTimer.Stop();
            _searchCts?.Cancel();
            AppSettings.Current.Save();
        };

        InitSea();
        InitNow();
        _ready = true;
        UpdatePlayerUi();
        UpdateBanner();
        UpdateFavEmpty();
        OnJobsChanged(null, null!);
        UpdateSearchSections();
        InitHome();
        ShowView("home");
        Loaded += (_, _) => SearchBox.Focus();
    }

    // ======================================================== Navegação

    void ShowView(string v)
    {
        ViewHome.Visibility = v == "home" ? Visibility.Visible : Visibility.Collapsed;
        ViewSearch.Visibility = v == "search" ? Visibility.Visible : Visibility.Collapsed;
        ViewLib.Visibility = v == "library" ? Visibility.Visible : Visibility.Collapsed;
        ViewFav.Visibility = v == "favorites" ? Visibility.Visible : Visibility.Collapsed;
        ViewPlaylist.Visibility = v == "playlist" ? Visibility.Visible : Visibility.Collapsed;
        ViewDl.Visibility = v == "downloads" ? Visibility.Visible : Visibility.Collapsed;
        ViewSet.Visibility = v == "settings" ? Visibility.Visible : Visibility.Collapsed;
        ShowHeader(v);
        CloseNow();
        if (v == "home") RefreshHome();
        if (v == "library") RefreshLibrary();
        if (v == "search") UpdateSearchSections();
        if (v == "favorites") UpdateFavEmpty();
        if (v == "settings") LoadSettingsUi();
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _navBusy) return;
        _navBusy = true;
        PlaylistList.SelectedItem = null;
        _navBusy = false;
        ShowView((string)((RadioButton)sender).Tag);
    }

    void PlaylistList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _navBusy) return;
        if (PlaylistList.SelectedItem is not Playlist pl) return;
        _navBusy = true;
        NavHome.IsChecked = false; NavSearch.IsChecked = false; NavLib.IsChecked = false; NavFav.IsChecked = false; NavDl.IsChecked = false; NavSet.IsChecked = false;
        _navBusy = false;
        SelectPlaylist(pl);
    }

    void SelectPlaylist(Playlist pl)
    {
        if (_curPl != null) _curPl.Tracks.CollectionChanged -= OnPlTracksChanged;
        _curPl = pl;
        pl.Tracks.CollectionChanged += OnPlTracksChanged;
        PlList.ItemsSource = pl.Tracks;
        PlCover.DataContext = pl;
        PlName.Text = pl.Name;
        UpdatePlHeader();
        ShowView("playlist");
    }

    // Clicar no item já escolhido não troca de tela, mas precisa sair do Tocando agora.
    void Nav_Click(object sender, RoutedEventArgs e) => CloseNow();

    void PlaylistList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src && ItemsControl.ContainerFromElement(PlaylistList, src) is ListBoxItem) CloseNow();
    }

    void OnPlTracksChanged(object? s, NotifyCollectionChangedEventArgs e) => UpdatePlHeader();

    void UpdatePlHeader()
    {
        if (_curPl == null) return;
        PlCount.Text = _curPl.CountText;
        PlEmpty.Visibility = _curPl.Tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_curPl != null) _curPl.Tracks.CollectionChanged -= OnPlTracksChanged;
        base.OnClosed(e);
    }

    // ======================================================== Busca

    void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; _ = DoSearchAsync(); }
    }

    void Search_Click(object sender, RoutedEventArgs e) => _ = DoSearchAsync();

    async Task DoSearchAsync()
    {
        var q = SearchBox.Text.Trim();
        if (q.Length == 0) return;
        if (!Core.Tools.AllReady)
        {
            SetStatus("Aguarde: os componentes ainda estão sendo preparados.");
            App.StartSetup();
            return;
        }
        _searchCts?.Cancel();
        using var cts = new CancellationTokenSource();
        _searchCts = cts;
        _lastQuery = q;
        if (!q.StartsWith("http", StringComparison.OrdinalIgnoreCase)) AppSettings.Current.RememberSearch(q);
        SetStatus("Buscando na fonte de áudio…");
        _noResults = false;
        SetSearching(true);
        ResultsList.ItemsSource = Results;
        BackToResultsBtn.Visibility = Visibility.Collapsed;
        _resultsStatus = null;
        ImportBtn.Visibility = Visibility.Collapsed;
        _importTracks = null;
        Results.Clear();
        PlaylistResults.Clear();
        UpdateSearchSections();
        try
        {
            List<Track> tracks;
            List<OnlinePlaylist> playlists = new();
            bool playlistsFailed = false;
            if (q.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var r = await YtDlp.ResolveLinkAsync(q, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                tracks = r.Tracks;
                if (r.IsPlaylist && tracks.Count > 0)
                {
                    _importTracks = tracks;
                    _importTitle = r.PlaylistTitle ?? "Playlist importada";
                    ImportBtn.Visibility = Visibility.Visible;
                }
            }
            else
            {
                var trackSearch = YtDlp.SearchAsync(q, 30, cts.Token);
                var playlistSearch = YtDlp.SearchPlaylistsAsync(q, 8, cts.Token);
                try { await Task.WhenAll(trackSearch, playlistSearch); }
                catch (YtDlpException) when (trackSearch.IsCompletedSuccessfully)
                {
                    AppPaths.Log("Busca de playlists: " + playlistSearch.Exception?.GetBaseException().Message);
                    playlistsFailed = true;
                }
                tracks = await trackSearch;
                if (!playlistsFailed) playlists = await playlistSearch;
            }

            cts.Token.ThrowIfCancellationRequested();
            foreach (var playlist in playlists) PlaylistResults.Add(playlist);
            foreach (var t in tracks) Results.Add(App.Library.Canon(t));
            _noResults = Results.Count == 0 && PlaylistResults.Count == 0;
            SetSearching(false);
            SetStatus(playlistsFailed
                ? $"{tracks.Count} faixa(s) · Não foi possível buscar playlists."
                : Results.Count == 0 && PlaylistResults.Count == 0 ? "Nada encontrado. Tente outros termos."
                : $"{tracks.Count} faixa(s) · {playlists.Count} playlist(s)");
            UpdateSearchSections();
            SearchScroll.ScrollToTop();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            AppPaths.Log("Busca: " + ex.Message);
            SetStatus(ex.Message);
        }
        finally { if (cts == _searchCts) { _searchCts = null; SetSearching(false); } }
    }

    async Task OpenOnlinePlaylistAsync(OnlinePlaylist playlist)
    {
        _searchCts?.Cancel();
        using var cts = new CancellationTokenSource();
        _searchCts = cts;
        var resultsStatus = $"{Results.OfType<Track>().Count()} faixa(s) · {PlaylistResults.Count} playlist(s)";
        SetStatus("Abrindo playlist…");
        try
        {
            var resolved = await YtDlp.ResolveLinkAsync(playlist.Url, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (resolved.Tracks.Count == 0)
            {
                SetStatus("Essa playlist não tem faixas disponíveis.");
                return;
            }
            _importTracks = resolved.Tracks.Select(App.Library.Canon).ToList();
            _importTitle = resolved.PlaylistTitle ?? playlist.Title;
            _resultsStatus = resultsStatus;
            ResultsList.ItemsSource = _importTracks;
            UpdateSearchSections();
            SearchScroll.ScrollToTop();
            ImportBtn.Visibility = Visibility.Visible;
            BackToResultsBtn.Visibility = Visibility.Visible;
            SetStatus($"{_importTitle} · {_importTracks.Count} faixa(s)");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            AppPaths.Log("Abrir playlist: " + ex.Message);
            SetStatus(ex.Message);
        }
        finally { if (cts == _searchCts) _searchCts = null; }
    }

    void BackToResults_Click(object sender, RoutedEventArgs e)
    {
        if (_resultsStatus == null) return;
        ResultsList.ItemsSource = Results;
        SetStatus(_resultsStatus);
        _resultsStatus = null;
        _importTracks = null;
        ImportBtn.Visibility = Visibility.Collapsed;
        BackToResultsBtn.Visibility = Visibility.Collapsed;
        UpdateSearchSections();
        SearchScroll.ScrollToTop();
    }

    void SetStatus(string s) { _lastStatus = s; SearchStatus.Text = s; }

    void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_importTracks == null) return;
        var name = Dialogs.Prompt(this, "Salvar como playlist", "Nome da playlist", _importTitle ?? "Playlist importada");
        if (name == null) return;
        var pl = App.Library.CreatePlaylist(name);
        App.Library.AddRangeToPlaylist(pl, _importTracks.Select(App.Library.Canon));
        ShowToast($"Playlist “{pl.Name}” criada com {pl.Tracks.Count} faixas");
        PlaylistList.SelectedItem = pl;
    }

    // ======================================================== Listas de faixas

    void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        var lb = (ListBox)sender;
        if (e.OriginalSource is not DependencyObject src) return;
        for (var d = src; d != null && d != lb; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        if (ItemsControl.ContainerFromElement(lb, src) is not ListBoxItem item) return;
        if (item.DataContext is Track t) PlayFrom(lb, t);
        else if (item.DataContext is OnlinePlaylist playlist) _ = OpenOnlinePlaylistAsync(playlist);
    }

    /// <summary>Teclado nas listas: Enter toca; a tecla de menu (ou Shift+F10) abre as opções da faixa.</summary>
    void List_KeyDown(object sender, KeyEventArgs e)
    {
        var lb = (ListBox)sender;
        if (lb.SelectedItem is not Track t) return;
        bool menu = e.Key == Key.Apps || (e.Key == Key.System && e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift);
        if (e.Key == Key.Enter) PlayFrom(lb, t);
        else if (menu && lb.ItemContainerGenerator.ContainerFromItem(t) is ListBoxItem row) ShowMore(row, t, lb);
        else return;
        e.Handled = true;
    }

    void PlayFrom(ListBox lb, Track t)
    {
        var all = lb.Items.OfType<Track>().ToList();
        _p.PlayQueue(all, Math.Max(0, all.FindIndex(x => x.Id == t.Id)));
    }

    void Row_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button b || b.Tag is not string tag) return;
        if (tag == "openPlaylist" && b.DataContext is OnlinePlaylist playlist)
        {
            e.Handled = true;
            _ = OpenOnlinePlaylistAsync(playlist);
            return;
        }
        if (b.DataContext is not Track t) return;
        e.Handled = true;
        var lb = (ListBox)sender;
        switch (tag)
        {
            case "fav":
                App.Library.ToggleFavorite(t);
                UpdateHeart();
                break;
            case "download":
                OpenDownload(new[] { t });
                break;
            case "more":
                ShowMore(b, t, lb);
                break;
        }
    }

    void ShowMore(FrameworkElement anchor, Track t, ListBox lb)
    {
        var cm = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        void Item(string glyph, string header, Action a) { var m = new MenuItem { Header = header, Icon = glyph }; m.Click += (_, _) => a(); cm.Items.Add(m); }
        Item("\uE768", "Tocar agora", () => PlayFrom(lb, t));
        Item("\uE710", "Adicionar à playlist…", () => AddToPlaylistFlow(t));
        Item("\uE896", "Baixar…", () => OpenDownload(new[] { t }));
        Item("\uE8C8", "Copiar link", () => { try { Clipboard.SetText(t.Url); ShowToast("Link copiado"); } catch { } });
        if (ReferenceEquals(lb, PlList) && _curPl != null)
        {
            cm.Items.Add(new Separator());
            Item("\uE74D", "Remover desta playlist", () => App.Library.RemoveFromPlaylist(_curPl, t));
        }
        cm.IsOpen = true;
    }

    void AddToPlaylistFlow(Track t)
    {
        var pls = App.Library.Playlists;
        var names = pls.Select(p => p.Name).Append("＋ Nova playlist…").ToList();
        int idx = Dialogs.Pick(this, "Adicionar à playlist", names);
        if (idx < 0) return;
        Playlist pl;
        if (idx == pls.Count)
        {
            var name = Dialogs.Prompt(this, "Nova playlist", "Nome da playlist");
            if (name == null) return;
            pl = App.Library.CreatePlaylist(name);
        }
        else pl = pls[idx];
        ShowToast(App.Library.AddToPlaylist(pl, t) ? $"Adicionada a “{pl.Name}”" : $"Já está em “{pl.Name}”");
    }

    void NewPlaylist_Click(object sender, RoutedEventArgs e)
    {
        var name = Dialogs.Prompt(this, "Nova playlist", "Nome da playlist");
        if (name == null) return;
        PlaylistList.SelectedItem = App.Library.CreatePlaylist(name);
    }

    // ======================================================== Favoritos / Playlist

    void UpdateFavEmpty()
    {
        int n = App.Library.Favorites.Count;
        FavCount.Text = n == 1 ? "1 faixa" : n + " faixas";
        LibFavCount.Text = FavCount.Text;
        LibFavTileCount.Text = FavCount.Text;
        FavEmpty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnFavsChanged(object? s, NotifyCollectionChangedEventArgs e) { UpdateFavEmpty(); UpdateHeart(); RefreshHeader(); }

    void FavPlay_Click(object sender, RoutedEventArgs e) { if (App.Library.Favorites.Count > 0) { _p.Shuffle = false; _p.PlayQueue(App.Library.Favorites.ToList(), 0); } }
    void FavShuffle_Click(object sender, RoutedEventArgs e) => StartShuffled(App.Library.Favorites.ToList());
    void PlPlay_Click(object sender, RoutedEventArgs e) { if (_curPl is { Tracks.Count: > 0 }) { _p.Shuffle = false; _p.PlayQueue(_curPl.Tracks.ToList(), 0); } }
    void PlShuffle_Click(object sender, RoutedEventArgs e) { if (_curPl != null) StartShuffled(_curPl.Tracks.ToList()); }
    void PlDownload_Click(object sender, RoutedEventArgs e) { if (_curPl is { Tracks.Count: > 0 }) OpenDownload(_curPl.Tracks.ToList()); }

    void StartShuffled(List<Track> list)
    {
        if (list.Count == 0) return;
        _p.Shuffle = true;
        _p.PlayQueue(list, new Random().Next(list.Count));
    }

    void PlRename_Click(object sender, RoutedEventArgs e)
    {
        if (_curPl == null) return;
        var name = Dialogs.Prompt(this, "Renomear playlist", "Novo nome", _curPl.Name);
        if (name == null) return;
        _curPl.Name = name;
        PlName.Text = name;
    }

    void PlDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_curPl == null) return;
        if (MessageBox.Show(this, $"Excluir a playlist “{_curPl.Name}”? As músicas não são apagadas de lugar nenhum.", "Excluir playlist",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var pl = _curPl;
        _curPl.Tracks.CollectionChanged -= OnPlTracksChanged;
        _curPl = null;
        PlList.ItemsSource = null;
        App.Library.DeletePlaylist(pl);
        NavHome.IsChecked = true;
    }

    // ======================================================== Downloads

    void OpenDownload(IList<Track> tracks)
    {
        if (!Core.Tools.AllReady)
        {
            ShowToast("Os componentes ainda estão sendo preparados.");
            App.StartSetup();
            return;
        }
        var dlg = new DownloadDialog(tracks) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        var r = dlg.Result;
        foreach (var t in tracks)
            App.Downloads.Enqueue(t, new DownloadRequest
            {
                Video = r.Video, AudioFormat = r.AudioFormat, AudioKbps = r.AudioKbps,
                Height = r.Height, Container = r.Container, Folder = r.Folder
            });
        ShowToast(tracks.Count == 1 ? "Download adicionado" : $"{tracks.Count} downloads adicionados");
        NavDl.IsChecked = true;
        CloseNow();
    }

    void Job_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button b || b.Tag is not string tag || b.DataContext is not DownloadJob job) return;
        e.Handled = true;
        switch (tag)
        {
            case "cancel": App.Downloads.Cancel(job); break;
            case "retry": App.Downloads.Retry(job); break;
            case "remove": App.Downloads.Remove(job); break;
            case "show": ShowInFolder(job); break;
        }
    }

    static void ShowInFolder(DownloadJob job)
    {
        try
        {
            var path = job.OutputPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            else if (Directory.Exists(job.Request.Folder))
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + job.Request.Folder + "\"") { UseShellExecute = true });
        }
        catch { }
    }

    void ClearDl_Click(object sender, RoutedEventArgs e) => App.Downloads.ClearFinished();

    void OnJobsChanged(object? s, NotifyCollectionChangedEventArgs? e) => RefreshJobs();

    void RefreshJobs()
    {
        int active = App.Downloads.ActiveCount;
        DlBadge.Text = active > 0 ? active.ToString() : "";
        DlBadge.Visibility = active > 0 ? Visibility.Visible : Visibility.Collapsed;
        DlEmpty.Visibility = App.Downloads.Jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LibDlTileCount.Text = active > 0 ? (active == 1 ? "1 em andamento" : active + " em andamento")
            : App.Downloads.Jobs.Count == 0 ? "Nenhum nesta sessão" : "Concluídos";
        if (_view == "downloads") RefreshHeader();
    }

    // ======================================================== Player

    void OnPlayerChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerService.Position)) UpdateSeek();
        else UpdatePlayerUi();
    }

    void SlowRefresh()
    {
        RefreshJobs();
        UpdateHeart();
        UpdateCover();
        if (ViewSet.Visibility == Visibility.Visible) CacheInfo.Text = FormatMb(AudioCache.SizeBytes()) + " em uso";
    }

    void UpdatePlayerUi()
    {
        var t = _p.Current;
        NpTitle.Text = t?.Title ?? "Nada tocando";
        NpArtist.Text = t?.Channel ?? "Escolha uma música para começar";
        var st = _p.StatusText;
        NpStatus.Text = st;
        NpStatus.Foreground = (Brush)FindResource(string.IsNullOrEmpty(_p.Error) ? "Muted" : "Coral");
        NpStatus.Visibility = string.IsNullOrEmpty(st) ? Visibility.Collapsed : Visibility.Visible;
        PlayBtn.Content = _p.IsLoading ? "\uE895" : _p.PlayGlyph;
        ShuffleBtn.Foreground = (Brush)FindResource(_p.Shuffle ? "Accent" : "Muted");
        RepeatBtn.Foreground = (Brush)FindResource(_p.Repeat > 0 ? "Accent" : "Muted");
        RepeatBtn.Content = _p.RepeatGlyph;
        MuteBtn.Content = NowMute.Content = _p.VolumeGlyph;
        _volUpdating = true; VolSlider.Value = NowVol.Value = _p.Volume; _volUpdating = false;
        SeekSlider.IsEnabled = t != null && !_p.IsLoading;
        UpdateNowUi();
        UpdateSeek();
        UpdateHeart();
        UpdateCover();
    }

    void UpdateSeek()
    {
        double dur = _p.Duration, pos = _p.Position;
        DurText.Text = NowDur.Text = dur > 0 ? Track.FormatTime(dur) : "0:00";
        if (_dragging) return;
        PosText.Text = NowPos.Text = Track.FormatTime(pos);
        _seekUpdating = true;
        SeekSlider.Maximum = NowSeek.Maximum = Math.Max(1, dur);
        SeekSlider.Value = NowSeek.Value = Math.Min(pos, SeekSlider.Maximum);
        _seekUpdating = false;
    }

    void UpdateHeart()
    {
        var t = _p.Current;
        bool fav = t?.IsFavorite == true;
        foreach (var b in new[] { NpHeart, NowHeart })
        {
            b.Content = fav ? "\uEB52" : "\uEB51";
            b.Foreground = (Brush)FindResource(fav ? "Coral" : "Muted");
            b.ToolTip = fav ? "Remover dos favoritos" : "Favoritar";
            b.IsEnabled = t != null;
        }
    }

    void UpdateCover()
    {
        var path = _p.Current?.ThumbPath;
        if (path == _coverPath) return;
        _coverPath = path;
        ImageSource? Load(string? size) => path == null ? null : new PathToImageConverter().Convert(path, typeof(ImageSource), size!, null!) as ImageSource;
        CoverImg.ImageSource = Load(null);
        NowCoverImg.ImageSource = Load("320");
    }

    void Play_Click(object s, RoutedEventArgs e) => _p.Toggle();
    void Next_Click(object s, RoutedEventArgs e) => _p.Next();
    void Prev_Click(object s, RoutedEventArgs e) => _p.Prev();
    void Shuffle_Click(object s, RoutedEventArgs e) { _p.Shuffle = !_p.Shuffle; UpdatePlayerUi(); }
    void Repeat_Click(object s, RoutedEventArgs e) { _p.CycleRepeat(); UpdatePlayerUi(); }
    void NpHeart_Click(object s, RoutedEventArgs e) { if (_p.Current != null) { App.Library.ToggleFavorite(_p.Current); UpdateHeart(); } }

    void Mute_Click(object s, RoutedEventArgs e)
    {
        if (_p.Volume > 0.001) { _lastVol = _p.Volume; _p.Volume = 0; }
        else _p.Volume = _lastVol > 0.001 ? _lastVol : 0.7;
        UpdatePlayerUi();
    }

    void Vol_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _volUpdating) return;
        _p.Volume = e.NewValue;
        _volUpdating = true; VolSlider.Value = NowVol.Value = _p.Volume; _volUpdating = false;
        MuteBtn.Content = NowMute.Content = _p.VolumeGlyph;
    }

    void Seek_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _seekUpdating) return;
        if (_dragging) { PosText.Text = NowPos.Text = Track.FormatTime(e.NewValue); return; }
        _p.Seek(e.NewValue);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key is Key.Tab or Key.Up or Key.Down or Key.Left or Key.Right) _keyboardNav = true;
        if (HandleShortcut(e.Key)) e.Handled = true;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        _keyboardNav = false;
    }

    // ======================================================== Aviso de componentes

    void OnSetupChanged(object? s, PropertyChangedEventArgs e) => Dispatcher.InvokeAsync(UpdateBanner);

    void UpdateBanner()
    {
        var st = App.Setup;
        SetupBanner.Visibility = st.Visible ? Visibility.Visible : Visibility.Collapsed;
        SetupText.Text = st.Message;
        SetupBar.Value = st.Progress;
        SetupBar.Visibility = st.Busy ? Visibility.Visible : Visibility.Collapsed;
        SetupRetry.Visibility = st.Failed ? Visibility.Visible : Visibility.Collapsed;
    }

    void SetupRetry_Click(object s, RoutedEventArgs e) => App.StartSetup();

    // ======================================================== Configurações

    static string FormatMb(long bytes) => bytes < 1024 * 1024 ? "0 MB" : $"{bytes / 1024.0 / 1024.0:0} MB";

    static void FillSimple(ComboBox cb, (string Text, object Tag)[] items, Func<object, bool> pick)
    {
        cb.Items.Clear();
        int sel = 0, i = 0;
        foreach (var (text, tag) in items)
        {
            cb.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
            if (pick(tag)) sel = i;
            i++;
        }
        cb.SelectedIndex = sel;
    }

    void LoadSettingsUi()
    {
        _settingsLoading = true;
        var s = AppSettings.Current;
        SetFolder.Text = s.DownloadDir;
        SetOverlay.IsChecked = s.OverlayEnabled;
        SetAuto.IsChecked = s.StartWithWindows;
        SetOcean.IsChecked = WaveEngine.IsOcean;
        SetCalm.IsChecked = !WaveEngine.IsOcean;
        SetReduce.IsChecked = s.ReduceMotion;
        FillSimple(SetPos, new (string, object)[] { ("Centro", "center"), ("Esquerda", "left"), ("Direita", "right") }, v => (string)v == s.OverlayPosition);
        FillSimple(SetCache, new (string, object)[] { ("250 MB", 250), ("500 MB", 500), ("1 GB", 1000), ("2 GB", 2000), ("5 GB", 5000) }, v => (int)v == s.CacheLimitMb);
        FillSimple(SetCookies, new (string, object)[] { ("Não usar", "none"), ("Firefox", "firefox"), ("Chrome", "chrome"), ("Edge", "edge"), ("Brave", "brave") }, v => (string)v == s.CookiesBrowser);
        CacheInfo.Text = FormatMb(AudioCache.SizeBytes()) + " em uso";
        _settingsLoading = false;
        _ = RefreshToolsInfoAsync();
    }

    async Task RefreshToolsInfoAsync()
    {
        ToolsInfo.Text = "Verificando…";
        string ver = Core.Tools.FindYtDlp() != null ? await YtDlp.GetVersionAsync() : "não instalado";
        string ff = Core.Tools.FindFfmpeg() != null ? "ok" : "não instalado";
        string dn = Core.Tools.FindDeno() != null ? "ok" : "não instalado";
        ToolsInfo.Text = $"yt-dlp: {ver}   ·   FFmpeg: {ff}   ·   Deno: {dn}\nLocal: {AppPaths.Root}";
    }

    void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || _settingsLoading) return;
        var s = AppSettings.Current;
        bool overlayWas = s.OverlayEnabled;
        s.OverlayEnabled = SetOverlay.IsChecked == true;
        if ((SetPos.SelectedItem as ComboBoxItem)?.Tag is string pos) s.OverlayPosition = pos;
        if ((SetCache.SelectedItem as ComboBoxItem)?.Tag is int mb) s.CacheLimitMb = mb;
        if ((SetCookies.SelectedItem as ComboBoxItem)?.Tag is string ck) s.CookiesBrowser = ck;
        bool auto = SetAuto.IsChecked == true;
        if (auto != s.StartWithWindows) { s.StartWithWindows = auto; Native.SetAutostart(auto); }
        var waves = SetOcean.IsChecked == true ? AppSettings.Ocean : AppSettings.Calm;
        bool look = waves != s.WaveIntensity || SetReduce.IsChecked != s.ReduceMotion;
        s.WaveIntensity = waves;
        s.ReduceMotion = SetReduce.IsChecked == true;
        if (look) ApplyLook();
        s.Save();
        App.ApplyOverlay();
        _ = overlayWas;
    }

    void SetFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Pasta de downloads", InitialDirectory = AppSettings.Current.DownloadDir };
        if (dlg.ShowDialog(this) != true) return;
        AppSettings.Current.DownloadDir = dlg.FolderName;
        AppSettings.Current.Save();
        SetFolder.Text = dlg.FolderName;
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Current.DownloadDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppSettings.Current.DownloadDir + "\"") { UseShellExecute = true });
        }
        catch { }
    }

    void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        AudioCache.Clear(_p.Current?.Id);
        CacheInfo.Text = FormatMb(AudioCache.SizeBytes()) + " em uso";
        ShowToast("Cache limpo");
    }

    async void UpdateYt_Click(object sender, RoutedEventArgs e)
    {
        UpdBtn.IsEnabled = false;
        UpdInfo.Text = "Atualizando o yt-dlp…";
        try { UpdInfo.Text = await YtDlp.UpdateAsync(CancellationToken.None); }
        catch (Exception ex) { UpdInfo.Text = ex.Message; }
        UpdBtn.IsEnabled = true;
        _ = RefreshToolsInfoAsync();
    }

    void Repair_Click(object sender, RoutedEventArgs e)
    {
        if (Core.Tools.AllReady) { UpdInfo.Text = "Tudo certo: todos os componentes estão instalados."; return; }
        UpdInfo.Text = "Baixando componentes ausentes: " + Core.Tools.MissingText();
        App.StartSetup();
    }

    // ======================================================== Toast

    void ShowToast(string text)
    {
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop(); _toastTimer.Start();
    }
}
