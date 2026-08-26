using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using BlindBop.Models;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace BlindBop;

public partial class MiniPlayerWindow : Window
{
    private readonly Func<Task> _previous;
    private readonly Func<Task> _playPause;
    private readonly Func<Task> _stop;
    private readonly Func<Task> _next;
    private readonly Func<int, Task> _setVolume;
    private bool _updatingVolume;

    public MiniPlayerWindow(
        Func<Task> previous,
        Func<Task> playPause,
        Func<Task> stop,
        Func<Task> next,
        Func<int, Task> setVolume)
    {
        InitializeComponent();
        _previous = previous;
        _playPause = playPause;
        _stop = stop;
        _next = next;
        _setVolume = setVolume;
    }

    public void ApplySnapshot(PlayerSnapshot snapshot)
    {
        MiniNowPlayingText.Text = snapshot.CurrentSong?.DisplayText ?? "Nothing playing";
        MiniElapsedText.Text = $"{FormatTime(snapshot.Elapsed)} / {FormatTime(snapshot.Duration)}";

        if (!MiniVolumeSlider.IsKeyboardFocusWithin && Math.Abs(MiniVolumeSlider.Value - snapshot.Volume) >= 1)
        {
            _updatingVolume = true;
            MiniVolumeSlider.Value = Math.Clamp(snapshot.Volume, 0, 100);
            _updatingVolume = false;
        }
    }

    public void Announce(string message)
    {
        MiniStatusText.Text = message;
        var peer = UIElementAutomationPeer.FromElement(MiniStatusText) ?? UIElementAutomationPeer.CreatePeerForElement(MiniStatusText);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private async Task RunAsync(Func<Task> action, string message)
    {
        try
        {
            await action();
            Announce(message);
        }
        catch (Exception ex)
        {
            Announce(ex.Message);
        }
    }

    private static string FormatTime(TimeSpan time)
    {
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    private async void PreviousButton_Click(object sender, RoutedEventArgs e) => await RunAsync(_previous, "Previous");
    private async void PlayPauseButton_Click(object sender, RoutedEventArgs e) => await RunAsync(_playPause, "Play/Pause");
    private async void StopButton_Click(object sender, RoutedEventArgs e) => await RunAsync(_stop, "Stopped");
    private async void NextButton_Click(object sender, RoutedEventArgs e) => await RunAsync(_next, "Next");

    private async void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolume || !IsLoaded)
        {
            return;
        }

        var volume = (int)Math.Round(e.NewValue);
        await RunAsync(async () => await _setVolume(volume), $"Volume {volume}");
    }

    private void OpenMainWindowButton_Click(object sender, RoutedEventArgs e)
    {
        Owner?.Show();
        Owner?.Activate();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
    }
}
