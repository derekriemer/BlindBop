using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using MpcNET.Types;

namespace BlindBop.Models;

public sealed class SongItem : INotifyPropertyChanged
{
    public SongItem(string path, string? artist, string? album, string? title, string? track, int durationSeconds, int position, int id, bool isCurrent)
    {
        Path = path;
        Artist = artist ?? string.Empty;
        Album = album ?? string.Empty;
        Title = title ?? string.Empty;
        Track = track ?? string.Empty;
        DurationSeconds = durationSeconds;
        Position = position;
        Id = id;
        _isCurrent = isCurrent;
    }

    public string Path { get; }
    public string Artist { get; }
    public string Album { get; }
    public string Title { get; }
    public string Track { get; }
    public int DurationSeconds { get; }
    public int Position { get; }
    public int Id { get; }
    private bool _isCurrent;

    public bool IsCurrent
    {
        get => _isCurrent;
        private set
        {
            if (_isCurrent == value)
            {
                return;
            }

            _isCurrent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PositionText));
            OnPropertyChanged(nameof(QueueDisplayText));
        }
    }

    public string ArtistOrUnknown => string.IsNullOrWhiteSpace(Artist) ? "Unknown Artist" : Artist;
    public string AlbumOrUnknown => string.IsNullOrWhiteSpace(Album) ? "Unknown Album" : Album;
    public string TitleOrPath => string.IsNullOrWhiteSpace(Title) ? Path : Title;
    public string ArtistSortText => ArtistOrUnknown.ToUpperInvariant();
    public string AlbumSortText => AlbumOrUnknown.ToUpperInvariant();
    public int TrackSortKey => int.TryParse(new string(Track.TakeWhile(char.IsDigit).ToArray()), out var trackNumber) ? trackNumber : int.MaxValue;
    public string PositionText => IsCurrent ? $"Playing: {Position + 1}" : (Position + 1).ToString();
    public string DurationText => DurationSeconds > 0 ? TimeSpan.FromSeconds(DurationSeconds).ToString(DurationSeconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : string.Empty;
    public string DisplayText => $"{ArtistOrUnknown} - {AlbumOrUnknown} - {TitleOrPath}";
    public string QueueDisplayText => $"{PositionText}. {DisplayText}";
    public string LibraryTrackText => string.IsNullOrWhiteSpace(Track) ? TitleOrPath : $"{Track}. {TitleOrPath}";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateCurrentMarker(bool isCurrent)
    {
        IsCurrent = isCurrent;
    }

    public override string ToString()
    {
        return DisplayText;
    }

    public static SongItem FromMpdFile(IMpdFile file, int currentSongId = -1)
    {
        var pathParts = file.Path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var fallbackArtist = pathParts.Length >= 3 ? pathParts[^3] : string.Empty;
        var fallbackAlbum = pathParts.Length >= 2 ? pathParts[^2] : string.Empty;
        var fallbackTitle = CleanFallbackTitle(System.IO.Path.GetFileNameWithoutExtension(file.Path));

        return new SongItem(
            file.Path,
            FirstValue(file.Artist, MetadataValue(file, "Artist"), MetadataValue(file, "AlbumArtist"), fallbackArtist),
            FirstValue(file.Album, MetadataValue(file, "Album"), fallbackAlbum),
            FirstValue(file.Title, MetadataValue(file, "Title"), fallbackTitle),
            FirstValue(file.Track, MetadataValue(file, "Track")),
            file.Time,
            file.Position,
            file.Id,
            file.Id >= 0 && file.Id == currentSongId);
    }

    private static string FirstValue(params string?[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    }

    private static string MetadataValue(IMpdFile file, string key)
    {
        if (file.UnknownMetadata.TryGetValue(key, out var value) ||
            file.UnknownMetadata.TryGetValue(key.ToLowerInvariant(), out value) ||
            file.UnknownMetadata.TryGetValue(key.ToUpperInvariant(), out value))
        {
            return value;
        }

        return string.Empty;
    }

    private static string CleanFallbackTitle(string title)
    {
        var cleaned = Regex.Replace(title, @"\.sync-conflict-\d{8}-\d{6}-[A-Z0-9]+$", string.Empty, RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"^\d+\s*[-_. ]\s*", string.Empty);
        return cleaned.Replace('_', ' ').Trim();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
