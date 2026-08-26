using System.Collections.ObjectModel;

namespace BlindBop.Models;

public sealed class LibraryNode
{
    public LibraryNode(string displayText, SongItem? song = null)
    {
        DisplayText = displayText;
        Song = song;
    }

    public string DisplayText { get; }
    public SongItem? Song { get; }
    public ObservableCollection<LibraryNode> Children { get; } = [];

    public IEnumerable<SongItem> Songs()
    {
        if (Song is not null)
        {
            yield return Song;
        }

        foreach (var child in Children)
        {
            foreach (var song in child.Songs())
            {
                yield return song;
            }
        }
    }

    public override string ToString()
    {
        return DisplayText;
    }
}
