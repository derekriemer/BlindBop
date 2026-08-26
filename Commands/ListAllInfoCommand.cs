using MpcNET;
using MpcNET.Types;

namespace BlindBop.Commands;

public sealed class ListAllInfoCommand : IMpcCommand<IEnumerable<IMpdFile>>
{
    public string Serialize()
    {
        return "listallinfo";
    }

    public IEnumerable<IMpdFile> Deserialize(SerializedResponse response)
    {
        var files = new List<IMpdFile>();
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in response.ResponseValues)
        {
            if (pair.Key.Equals("file", StringComparison.OrdinalIgnoreCase))
            {
                AddCurrentFile();
                metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["file"] = pair.Value
                };
                continue;
            }

            if (metadata.Count > 0)
            {
                metadata[pair.Key] = pair.Value;
            }
        }

        AddCurrentFile();
        return files;

        void AddCurrentFile()
        {
            if (!metadata.TryGetValue("file", out var path) || string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            files.Add(new MpdFileAdapter
            {
                Path = path,
                Name = StringValue("Name"),
                Time = IntValue("Time"),
                Album = StringValue("Album"),
                Artist = StringValue("Artist"),
                AlbumArtist = StringValue("AlbumArtist"),
                Title = StringValue("Title"),
                Track = StringValue("Track"),
                Genre = StringValue("Genre"),
                Date = StringValue("Date"),
                Composer = StringValue("Composer"),
                Performer = StringValue("Performer"),
                Comment = StringValue("Comment"),
                Disc = IntValue("Disc"),
                Position = IntValue("Pos", -1),
                Id = IntValue("Id", -1),
                UnknownMetadata = UnknownMetadata()
            });
        }

        string StringValue(string key)
        {
            return metadata.TryGetValue(key, out var value) ? value : string.Empty;
        }

        int IntValue(string key, int fallback = 0)
        {
            return int.TryParse(StringValue(key), out var value) ? value : fallback;
        }

        IReadOnlyDictionary<string, string> UnknownMetadata()
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "file",
                "Time",
                "Album",
                "Artist",
                "AlbumArtist",
                "Title",
                "Track",
                "Name",
                "Genre",
                "Date",
                "Composer",
                "Performer",
                "Comment",
                "Disc",
                "Pos",
                "Id"
            };

            return metadata
                .Where(pair => !known.Contains(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        }
    }
}
