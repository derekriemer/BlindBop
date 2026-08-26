using MpcNET.Types;

namespace BlindBop.Commands;

internal sealed class MpdFileAdapter : IMpdFile
{
    public string Path { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Time { get; init; }
    public string Album { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string AlbumArtist { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Track { get; init; } = string.Empty;
    public string Genre { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public string Composer { get; init; } = string.Empty;
    public string Performer { get; init; } = string.Empty;
    public string Comment { get; init; } = string.Empty;
    public int Disc { get; init; }
    public int Position { get; set; }
    public int Id { get; init; } = -1;
    public IReadOnlyDictionary<string, string> UnknownMetadata { get; init; } = new Dictionary<string, string>();
    public bool HasTime => Time > 0;
    public bool HasAlbum => !string.IsNullOrWhiteSpace(Album);
    public bool HasArtist => !string.IsNullOrWhiteSpace(Artist);
    public bool HasAlbumArtist => !string.IsNullOrWhiteSpace(AlbumArtist);
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
    public bool HasTrack => !string.IsNullOrWhiteSpace(Track);
    public bool HasName => !string.IsNullOrWhiteSpace(Name);
    public bool HasGenre => !string.IsNullOrWhiteSpace(Genre);
    public bool HasDate => !string.IsNullOrWhiteSpace(Date);
    public bool HasComposer => !string.IsNullOrWhiteSpace(Composer);
    public bool HasPerformer => !string.IsNullOrWhiteSpace(Performer);
    public bool HasComment => !string.IsNullOrWhiteSpace(Comment);
    public bool HasDisc => Disc > 0;
    public bool HasPos => Position >= 0;
    public bool HasId => Id >= 0;
}
