using System;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

public sealed class Track : ObservableBase
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Channel { get; set; } = "";
    public int Duration { get; set; }

    [JsonIgnore] public string Url => "https://www.youtube.com/watch?v=" + Id;
    [JsonIgnore] public string DurationText => Duration <= 0 ? "" : FormatTime(Duration);

    public static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    bool _fav;
    [JsonIgnore] public bool IsFavorite { get => _fav; set => Set(ref _fav, value); }

    bool _cur;
    [JsonIgnore] public bool IsCurrent { get => _cur; set => Set(ref _cur, value); }

    string? _thumb;
    bool _thumbAsked;
    [JsonIgnore]
    public string? ThumbPath
    {
        get
        {
            if (!_thumbAsked && !string.IsNullOrEmpty(Id))
            {
                _thumbAsked = true;
                var ctx = SynchronizationContext.Current;
                _ = LoadThumbAsync(ctx);
            }
            return _thumb;
        }
    }

    async Task LoadThumbAsync(SynchronizationContext? ctx)
    {
        var p = await ThumbStore.GetAsync(Id).ConfigureAwait(false);
        if (p == null) return;
        _thumb = p;
        if (ctx != null) ctx.Post(_ => Raise(nameof(ThumbPath)), null);
        else Raise(nameof(ThumbPath));
    }
}

public sealed class YouTubePlaylist : ObservableBase
{
    public string Id { get; }
    public string Title { get; }
    public string Channel { get; }
    public string? ThumbnailUrl { get; }
    public YouTubePlaylist(string id, string title, string channel, string? thumbnailUrl = null)
    { Id = id; Title = title; Channel = channel; ThumbnailUrl = thumbnailUrl; }
    string? _thumb;
    bool _asked;
    public string? ThumbPath
    {
        get
        {
            if (!_asked && !string.IsNullOrWhiteSpace(ThumbnailUrl))
            { _asked = true; _ = LoadThumbAsync(SynchronizationContext.Current); }
            return _thumb;
        }
    }
    async Task LoadThumbAsync(SynchronizationContext? context)
    {
        _thumb = await ThumbStore.GetUrlAsync(ThumbnailUrl!).ConfigureAwait(false);
        if (context != null) context.Post(_ => Raise(nameof(ThumbPath)), null);
        else Raise(nameof(ThumbPath));
    }
    public string Url => "https://www.youtube.com/playlist?list=" + Uri.EscapeDataString(Id);
    public string Subtitle => string.IsNullOrWhiteSpace(Channel) ? "Playlist do YouTube" : "Playlist do YouTube · " + Channel;
}

public sealed class Playlist : ObservableBase
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    public ObservableCollection<Track> Tracks { get; set; } = new();

    [JsonIgnore] public Track? CoverTrack => Tracks.Count == 0 ? null : Tracks[0];

    [JsonIgnore] public string CountText => Tracks.Count == 1 ? "1 faixa" : Tracks.Count + " faixas";
    public void RefreshCount() { Raise(nameof(CountText)); Raise(nameof(CoverTrack)); }
}
