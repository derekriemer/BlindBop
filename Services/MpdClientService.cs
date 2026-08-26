using System.Collections.Generic;
using System.Net;
using BlindBop.Commands;
using BlindBop.Models;
using MpcNET;
using MpcNET.Commands.Database;
using MpcNET.Commands.Playback;
using MpcNET.Commands.Queue;
using MpcNET.Commands.Reflection;
using MpcNET.Commands.Status;
using MpcNET.Message;
using MpcNET.Tags;
using MpcNET.Types;

namespace BlindBop.Services;

public sealed class MpdClientService : IDisposable
{
    private const int LargeResultWindowEnd = 100_000;
    private MpcConnection? _connection;

    public bool IsConnected => _connection?.IsConnected == true;

    public async Task ConnectAsync(ConnectionSettings settings)
    {
        DisposeConnection();

        var addresses = await Dns.GetHostAddressesAsync(settings.Host);
        var address = addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            ?? addresses.FirstOrDefault()
            ?? throw new InvalidOperationException($"Could not resolve host {settings.Host}.");

        _connection = new MpcConnection(new IPEndPoint(address, settings.Port));
        await _connection.ConnectAsync(CancellationToken.None);

        if (!_connection.IsConnected)
        {
            throw new InvalidOperationException("MPD did not accept the connection.");
        }

        if (!string.IsNullOrWhiteSpace(settings.Password))
        {
            await SendAsync(new PasswordCommand(settings.Password));
        }
    }

    public async Task<IReadOnlyList<SongItem>> GetLibraryAsync()
    {
        var taggedFiles = await GetTaggedLibraryFilesAsync();
        var fallbackFiles = await GetFallbackLibraryFilesAsync();
        var files = MergeFiles(fallbackFiles, taggedFiles);

        var songs = files
            .Select(file => SongItem.FromMpdFile(file))
            .OrderBy(song => song.ArtistSortText)
            .ThenBy(song => song.AlbumSortText)
            .ThenBy(song => song.TrackSortKey)
            .ThenBy(song => song.TitleOrPath)
            .ToList();

        var filesWithoutArtistTag = files.Count(file => string.IsNullOrWhiteSpace(file.Artist));
        var unknownArtists = songs.Count(song => string.IsNullOrWhiteSpace(song.Artist));
        LogService.LogMessage($"Loaded library tracks: {songs.Count}; MPD tag files: {taggedFiles.Count}; fallback files: {fallbackFiles.Count}; files without MPD Artist tag: {filesWithoutArtistTag}; tracks without display artist after fallback: {unknownArtists}.");
        LogLibrarySample(files);
        return songs;
    }

    public async Task<IReadOnlyList<SongItem>> SearchAsync(string query, string mode)
    {
        var files = await SearchFilesAsync(query, mode);
        return files
            .Select(file => SongItem.FromMpdFile(file))
            .OrderBy(song => song.ArtistSortText)
            .ThenBy(song => song.AlbumSortText)
            .ThenBy(song => song.TrackSortKey)
            .ThenBy(song => song.TitleOrPath)
            .Take(500)
            .ToList();
    }

    private async Task<IReadOnlyList<IMpdFile>> SearchFilesAsync(string query, string mode)
    {
        var tags = mode switch
        {
            "Artist" => [FindTags.Artist],
            "Album" => [FindTags.Album],
            "Title" => [FindTags.Title],
            "Filename" => [FindTags.File],
            _ => new[] { FindTags.Artist, FindTags.Album, FindTags.Title, FindTags.File }
        };

        var byPath = new Dictionary<string, IMpdFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            try
            {
                var results = await SendAsync(new SearchCommand(tag, query, 0, 500));
                foreach (var file in results)
                {
                    byPath[file.Path] = file;
                }
            }
            catch (Exception ex)
            {
                LogService.LogMessage($"MPD search failed for {tag.Value}: {ex.Message}");
            }
        }

        LogService.LogMessage($"MPD search query '{query}' mode '{mode}' returned {byPath.Count} unique tracks.");
        return byPath.Values.ToList();
    }

    public async Task<PlayerSnapshot> GetSnapshotAsync()
    {
        var status = await SendAsync(new StatusCommand());
        var current = await SendAsync(new CurrentSongCommand());
        var queue = await SendAsync(new PlaylistInfoCommand());
        var queueItems = queue.Select(file => SongItem.FromMpdFile(file, status.SongId)).ToList();
        var currentSong = current is null ? null : SongItem.FromMpdFile(current, status.SongId);

        return new PlayerSnapshot(
            queueItems,
            currentSong,
            status.State.ToString(),
            status.Volume,
            status.Elapsed,
            status.Duration);
    }

    public async Task PlayLibrarySongAsync(SongItem song)
    {
        var addedId = await AddSongAndGetIdAsync(song.Path, position: 0);
        await SendAsync(new PlayIdCommand(addedId));
    }

    public async Task AddSongAsync(SongItem song, bool next)
    {
        if (next)
        {
            var status = await SendAsync(new StatusCommand());
            var position = status.Song >= 0 ? status.Song + 1 : 0;
            await SendAsync(new AddIdCommand(song.Path, position));
            return;
        }

        await SendAsync(new AddCommand(song.Path));
    }

    public async Task AddSongsAsync(IReadOnlyList<SongItem> songs, bool next)
    {
        if (songs.Count == 0)
        {
            return;
        }

        if (next)
        {
            var status = await SendAsync(new StatusCommand());
            var position = status.Song >= 0 ? status.Song + 1 : 0;
            foreach (var song in songs)
            {
                await SendAsync(new AddIdCommand(song.Path, position));
                position++;
            }

            return;
        }

        foreach (var song in songs)
        {
            await SendAsync(new AddCommand(song.Path));
        }
    }

    public async Task PlayQueueSongAsync(SongItem song)
    {
        await SendAsync(new PlayIdCommand(song.Id));
    }

    public async Task RemoveQueueSongAsync(SongItem song)
    {
        await SendAsync(new DeleteIdCommand(song.Id));
    }

    public async Task MoveQueueSongAsync(SongItem song, int destinationPosition)
    {
        await SendAsync(new MoveIdCommand(song.Id, destinationPosition));
    }

    public async Task ClearQueueAsync()
    {
        await SendAsync(new ClearCommand());
    }

    public async Task PreviousAsync()
    {
        await SendAsync(new PreviousCommand());
    }

    public async Task PlayPauseAsync()
    {
        await SendAsync(new PauseResumeCommand());
    }

    public async Task StopAsync()
    {
        await SendAsync(new StopCommand());
    }

    public async Task NextAsync()
    {
        await SendAsync(new NextCommand());
    }

    public async Task SetVolumeAsync(int volume)
    {
        await SendAsync(new SetVolumeCommand((byte)Math.Clamp(volume, 0, 100)));
    }

    public void Dispose()
    {
        DisposeConnection();
    }

    private async Task<int> AddSongAndGetIdAsync(string path, int position)
    {
        var response = await SendAsync(new AddIdCommand(path, position));
        if (int.TryParse(response, out var id))
        {
            return id;
        }

        var queue = await SendAsync(new PlaylistInfoCommand());
        var added = queue.FirstOrDefault(file => file.Path == path && file.Position == position)
            ?? queue.FirstOrDefault(file => file.Path == path);
        return added?.Id ?? throw new InvalidOperationException("MPD added the song but did not return a usable queue id.");
    }

    private async Task<T> SendAsync<T>(IMpcCommand<T> command)
    {
        var connection = _connection ?? throw new InvalidOperationException("Not connected to MPD.");
        IMpdMessage<T> message = await connection.SendAsync(command);
        if (!message.IsResponseValid || message.Response.Result.Error)
        {
            var error = message.Response.Result.MpdError;
            if (string.IsNullOrWhiteSpace(error))
            {
                error = message.Response.Result.ErrorMessage;
            }

            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "MPD command failed." : error);
        }

        return message.Response.Content;
    }

    private async Task<IReadOnlyList<IMpdFile>> GetDirectoryFilesAsync(string path)
    {
        var entries = await SendAsync(new LsInfoCommand(path));
        var files = new List<IMpdFile>();

        foreach (var entry in entries)
        {
            if (entry is IMpdFile file)
            {
                files.Add(file);
            }
            else if (entry is MpdDirectory directory)
            {
                var childFiles = await GetDirectoryFilesAsync(directory.Path);
                files.AddRange(childFiles);
            }
        }

        return files;
    }

    private async Task<IReadOnlyList<IMpdFile>> GetTaggedLibraryFilesAsync()
    {
        try
        {
            var artists = (await SendAsync(new ListCommand(MpdTags.Artist)))
                .Where(artist => !string.IsNullOrWhiteSpace(artist))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(artist => artist)
                .ToList();

            var byPath = new Dictionary<string, IMpdFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var artist in artists)
            {
                var filters = new List<KeyValuePair<ITag, string>>
                {
                    new(FindTags.Artist, artist)
                };
                var files = await SendAsync(new FindCommand(filters, 0, LargeResultWindowEnd));
                foreach (var file in files)
                {
                    byPath[file.Path] = file;
                }
            }

            LogService.LogMessage($"MPD tag library query found {artists.Count()} artists and {byPath.Count} unique tracks.");
            return byPath.Values.ToList();
        }
        catch (Exception ex)
        {
            LogService.LogMessage($"MPD tag library query failed; falling back to file enumeration. {ex.Message}");
            return [];
        }
    }

    private async Task<IReadOnlyList<IMpdFile>> GetFallbackLibraryFilesAsync()
    {
        var files = (await SendAsync(new ListAllInfoCommand())).ToList();
        if (files.Count == 0)
        {
            files = (await GetDirectoryFilesAsync(string.Empty)).ToList();
        }

        return files;
    }

    private static IReadOnlyList<IMpdFile> MergeFiles(IReadOnlyList<IMpdFile> fallbackFiles, IReadOnlyList<IMpdFile> taggedFiles)
    {
        var byPath = new Dictionary<string, IMpdFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in fallbackFiles)
        {
            byPath[file.Path] = file;
        }

        foreach (var file in taggedFiles)
        {
            byPath[file.Path] = file;
        }

        return byPath.Values.ToList();
    }

    private static void LogLibrarySample(IReadOnlyList<IMpdFile> files)
    {
        var samples = files.Take(10)
            .Select(file =>
            {
                var unknown = string.Join(", ", file.UnknownMetadata.Select(pair => $"{pair.Key}={pair.Value}"));
                return $"Path={file.Path}; Artist={file.Artist}; Album={file.Album}; Title={file.Title}; UnknownMetadata=[{unknown}]";
            });

        LogService.LogMessage("Library metadata sample:\n" + string.Join("\n", samples));
    }

    private void DisposeConnection()
    {
        if (_connection is null)
        {
            return;
        }

        _connection.Dispose();
        _connection = null;
    }
}
