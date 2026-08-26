namespace BlindBop.Models;

public sealed class PlayerSnapshot
{
    public static PlayerSnapshot Empty { get; } = new([], null, "Stopped", 0, TimeSpan.Zero, TimeSpan.Zero);

    public PlayerSnapshot(IReadOnlyList<SongItem> queue, SongItem? currentSong, string playbackState, int volume, TimeSpan elapsed, TimeSpan duration)
    {
        Queue = queue;
        CurrentSong = currentSong;
        PlaybackState = playbackState;
        Volume = volume;
        Elapsed = elapsed;
        Duration = duration;
    }

    public IReadOnlyList<SongItem> Queue { get; }
    public SongItem? CurrentSong { get; }
    public string PlaybackState { get; }
    public int Volume { get; }
    public TimeSpan Elapsed { get; }
    public TimeSpan Duration { get; }
}
