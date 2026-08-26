using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BlindBop.Models;
using BlindBop.Services;
using Forms = System.Windows.Forms;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListViewItem = System.Windows.Controls.ListViewItem;
using MessageBox = System.Windows.MessageBox;

namespace BlindBop;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly MpdClientService _mpdClient = new();
    private readonly AppSettingsService _settingsService = new();
    private readonly DispatcherTimer _refreshTimer = new();
    private bool _isSearchView;
    private bool _isPlayerMode;
    private bool _updatingVolume;
    private ConnectionSettings _settings = new();
    private MiniPlayerWindow? _miniPlayerWindow;
    private PlayerSnapshot _lastSnapshot = PlayerSnapshot.Empty;
    private IReadOnlyList<SongItem> _librarySongs = [];
    private readonly Forms.StatusStrip _nativeStatusStrip = new();
    private readonly Forms.ToolStripStatusLabel _connectionStatusLabel = new("Not connected");
    private readonly Forms.ToolStripStatusLabel _playbackStatusLabel = new("Stopped");
    private readonly Forms.ToolStripStatusLabel _nowPlayingStatusLabel = new("Now playing: Nothing");
    private readonly Forms.ToolStripStatusLabel _lastResultStatusLabel = new("Ready");

    public ObservableCollection<LibraryNode> LibraryNodes { get; } = [];
    public ObservableCollection<SongItem> SearchResults { get; } = [];
    public ObservableCollection<SongItem> Queue { get; } = [];

    public bool IsSearchView
    {
        get => _isSearchView;
        set
        {
            if (_isSearchView == value)
            {
                return;
            }

            _isSearchView = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        InitializeNativeStatusBar();

        _refreshTimer.Interval = TimeSpan.FromSeconds(2);
        _refreshTimer.Tick += async (_, _) => await RefreshFromMpdAsync();
    }

    private void InitializeNativeStatusBar()
    {
        _nativeStatusStrip.SizingGrip = false;
        _nativeStatusStrip.Items.Add(_connectionStatusLabel);
        _nativeStatusStrip.Items.Add(_playbackStatusLabel);
        _nativeStatusStrip.Items.Add(_nowPlayingStatusLabel);
        _nativeStatusStrip.Items.Add(_lastResultStatusLabel);
        _nowPlayingStatusLabel.Spring = true;
        _nowPlayingStatusLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
        NativeStatusHost.Child = _nativeStatusStrip;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings = _settingsService.Load();
            await ConnectWithDialogAsync(showOnFailure: true);
        }
        catch (Exception ex)
        {
            LogService.Log(ex);
            ShowConnectionError(ex);
        }
    }

    private async Task ConnectWithDialogAsync(bool showOnFailure)
    {
        if (!string.IsNullOrWhiteSpace(_settings.Host))
        {
            try
            {
                await ConnectAsync(_settings);
                return;
            }
            catch (Exception ex) when (showOnFailure)
            {
                LogService.Log(ex);
                SetLastResult($"Connection failed: {ex.Message}");
            }
        }

        while (true)
        {
            var dialog = new ConnectionWindow(_settings) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            _settings = dialog.Settings;
            try
            {
                await ConnectAsync(_settings);
                return;
            }
            catch (Exception ex)
            {
                LogService.Log(ex);
                ShowConnectionError(ex);
            }
        }
    }

    private async Task ConnectAsync(ConnectionSettings settings)
    {
        await _mpdClient.ConnectAsync(settings);
        if (settings.Remember)
        {
            _settingsService.Save(settings);
        }

        _connectionStatusLabel.Text = $"Connected to {settings.Host}:{settings.Port}";
        SetLastResult("Connected");
        _refreshTimer.Start();
        await RefreshLibraryAsync();
        await RefreshFromMpdAsync();
        SearchTextBox.Focus();
    }

    private void ShowConnectionError(Exception ex)
    {
        _connectionStatusLabel.Text = "Not connected";
        SetLastResult($"Connection failed: {ex.Message}");
        MessageBox.Show(
            this,
            $"Could not connect to MPD.\n\n{ex.Message}\n\nLog: {LogService.LogPath}",
            "Connection Failed",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private async Task RefreshLibraryAsync()
    {
        var songs = await _mpdClient.GetLibraryAsync();
        _librarySongs = songs;
        LibraryNodes.Clear();

        foreach (var artistGroup in songs.OrderBy(s => s.ArtistSortText).GroupBy(s => s.ArtistSortText))
        {
            var artistNode = new LibraryNode(artistGroup.First().ArtistOrUnknown);
            foreach (var albumGroup in artistGroup.OrderBy(s => s.AlbumSortText).GroupBy(s => s.AlbumSortText))
            {
                var albumNode = new LibraryNode(albumGroup.First().AlbumOrUnknown);
                foreach (var song in albumGroup.OrderBy(s => s.TrackSortKey).ThenBy(s => s.TitleOrPath))
                {
                    albumNode.Children.Add(new LibraryNode(song.LibraryTrackText, song));
                }

                artistNode.Children.Add(albumNode);
            }

            LibraryNodes.Add(artistNode);
        }

        SetLastResult($"Loaded {songs.Count} library tracks");
    }

    private async Task RefreshFromMpdAsync()
    {
        if (!_mpdClient.IsConnected)
        {
            return;
        }

        try
        {
            var snapshot = await _mpdClient.GetSnapshotAsync();
            _lastSnapshot = snapshot;
            ApplyQueueSnapshot(snapshot.Queue);

            _playbackStatusLabel.Text = snapshot.PlaybackState;
            _nowPlayingStatusLabel.Text = BuildNowPlayingStatus(snapshot);
            NowPlayingText.Text = snapshot.CurrentSong?.DisplayText ?? "Nothing playing";
            ElapsedText.Text = $"{FormatTime(snapshot.Elapsed)} / {FormatTime(snapshot.Duration)}";
            UpdateStatusBarAutomationName();

            if (!VolumeSlider.IsKeyboardFocusWithin && Math.Abs(VolumeSlider.Value - snapshot.Volume) >= 1)
            {
                _updatingVolume = true;
                VolumeSlider.Value = Math.Clamp(snapshot.Volume, 0, 100);
                _updatingVolume = false;
            }

            _miniPlayerWindow?.ApplySnapshot(snapshot);
        }
        catch (Exception ex)
        {
            SetLastResult($"Refresh failed: {ex.Message}");
        }
    }

    private void ApplyQueueSnapshot(IReadOnlyList<SongItem> snapshotQueue)
    {
        if (TryUpdateQueueInPlace(snapshotQueue))
        {
            return;
        }

        var selectedId = SelectedQueueSong()?.Id;
        var selectedIndex = QueueListView.SelectedIndex;
        var queueHadFocus = QueueListView.IsKeyboardFocusWithin;

        Queue.Clear();
        foreach (var item in snapshotQueue)
        {
            Queue.Add(item);
        }

        if (!queueHadFocus)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            var itemToSelect = selectedId is null ? null : Queue.FirstOrDefault(song => song.Id == selectedId);
            if (itemToSelect is null && Queue.Count > 0)
            {
                itemToSelect = Queue[Math.Clamp(selectedIndex, 0, Queue.Count - 1)];
            }

            if (itemToSelect is not null)
            {
                QueueListView.SelectedItem = itemToSelect;
                QueueListView.ScrollIntoView(itemToSelect);
                QueueListView.UpdateLayout();
                if (QueueListView.ItemContainerGenerator.ContainerFromItem(itemToSelect) is ListViewItem item)
                {
                    item.Focus();
                }
            }
        }, DispatcherPriority.Background);
    }

    private void FocusCurrentQueueSong()
    {
        var itemToSelect = Queue.FirstOrDefault(song => song.IsCurrent) ?? SelectedQueueSong() ?? Queue.FirstOrDefault();
        if (itemToSelect is null)
        {
            QueueListView.Focus();
            return;
        }

        QueueListView.SelectedItem = itemToSelect;
        QueueListView.ScrollIntoView(itemToSelect);
        QueueListView.UpdateLayout();
        if (QueueListView.ItemContainerGenerator.ContainerFromItem(itemToSelect) is ListViewItem item)
        {
            item.Focus();
        }
        else
        {
            QueueListView.Focus();
        }
    }

    private bool TryUpdateQueueInPlace(IReadOnlyList<SongItem> snapshotQueue)
    {
        if (Queue.Count != snapshotQueue.Count)
        {
            return false;
        }

        for (var i = 0; i < Queue.Count; i++)
        {
            var current = Queue[i];
            var next = snapshotQueue[i];
            if (current.Id != next.Id ||
                current.Position != next.Position ||
                current.DisplayText != next.DisplayText ||
                current.DurationSeconds != next.DurationSeconds)
            {
                return false;
            }
        }

        for (var i = 0; i < Queue.Count; i++)
        {
            Queue[i].UpdateCurrentMarker(snapshotQueue[i].IsCurrent);
        }

        return true;
    }

    private async Task RunMpdActionAsync(Func<Task> action, string successMessage)
    {
        try
        {
            await action();
            SetLastResult(successMessage);
            await RefreshFromMpdAsync();
        }
        catch (Exception ex)
        {
            SetLastResult(ex.Message);
        }
    }

    private SongItem? SelectedLibrarySong()
    {
        return LibraryTreeView.SelectedItem is LibraryNode { Song: not null } node ? node.Song : null;
    }

    private LibraryNode? SelectedLibraryNode()
    {
        return LibraryTreeView.SelectedItem as LibraryNode;
    }

    private SongItem? SelectedSearchSong()
    {
        return SearchResultsListView.SelectedItem as SongItem;
    }

    private SongItem? SelectedQueueSong()
    {
        return QueueListView.SelectedItem as SongItem;
    }

    private async Task PlayLibrarySongAsync(SongItem? song)
    {
        if (song is null)
        {
            return;
        }

        await RunMpdActionAsync(async () => await _mpdClient.PlayLibrarySongAsync(song), $"Playing {song.DisplayText}");
    }

    private async Task AddSongAsync(SongItem? song, bool next)
    {
        if (song is null)
        {
            return;
        }

        await RunMpdActionAsync(async () => await _mpdClient.AddSongAsync(song, next), next ? $"Added next: {song.DisplayText}" : $"Added: {song.DisplayText}");
    }

    private async Task AddLibraryNodeAsync(LibraryNode? node, bool next)
    {
        if (node is null)
        {
            return;
        }

        var songs = node.Songs().ToList();
        if (songs.Count == 0)
        {
            return;
        }

        await RunMpdActionAsync(
            async () => await _mpdClient.AddSongsAsync(songs, next),
            next ? $"Added next: {songs.Count} tracks" : $"Added {songs.Count} tracks");
    }

    private async Task PlayLibraryNodeAsync(LibraryNode? node)
    {
        if (node?.Song is not null)
        {
            await PlayLibrarySongAsync(node.Song);
            return;
        }

        var firstSong = node?.Songs().FirstOrDefault();
        await PlayLibrarySongAsync(firstSong);
    }

    private async Task PlayQueueSongAsync()
    {
        var song = SelectedQueueSong();
        if (song is null)
        {
            return;
        }

        await RunMpdActionAsync(async () => await _mpdClient.PlayQueueSongAsync(song), $"Playing position {song.Position + 1}");
    }

    private async Task MoveSelectedQueueSongAsync(int targetPosition)
    {
        var song = SelectedQueueSong();
        if (song is null)
        {
            return;
        }

        var boundedTarget = Math.Clamp(targetPosition, 0, Math.Max(Queue.Count - 1, 0));
        await RunMpdActionAsync(async () => await _mpdClient.MoveQueueSongAsync(song, boundedTarget), $"Moved to position {boundedTarget + 1}");
    }

    private async Task RemoveSelectedQueueSongAsync()
    {
        var song = SelectedQueueSong();
        if (song is null)
        {
            return;
        }

        await RunMpdActionAsync(async () => await _mpdClient.RemoveQueueSongAsync(song), $"Removed position {song.Position + 1}");
    }

    private async Task ClearQueueAsync()
    {
        if (Queue.Count == 0)
        {
            SetLastResult("Queue is already empty");
            return;
        }

        var result = MessageBox.Show(this, "Clear the MPD queue?", "Clear Queue", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (result == MessageBoxResult.Yes)
        {
            await RunMpdActionAsync(async () => await _mpdClient.ClearQueueAsync(), "Queue cleared");
        }
    }

    private async Task SearchAsync()
    {
        var query = SearchTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            ClearSearch();
            return;
        }

        var mode = ((ComboBoxItem)SearchModeComboBox.SelectedItem).Content?.ToString() ?? "All";
        var localResults = SearchLoadedLibrary(query, mode);
        var mpdResults = await _mpdClient.SearchAsync(query, mode);
        var results = MergeSearchResults(localResults, mpdResults);
        SearchResults.Clear();
        foreach (var song in results)
        {
            SearchResults.Add(song);
        }

        IsSearchView = true;
        SearchResultsListView.Focus();
        SetLastResult($"Found {results.Count} tracks");
    }

    private IReadOnlyList<SongItem> SearchLoadedLibrary(string query, string mode)
    {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return _librarySongs
            .Where(song => terms.All(term => SearchText(song, mode).Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(song => song.ArtistSortText)
            .ThenBy(song => song.AlbumSortText)
            .ThenBy(song => song.TrackSortKey)
            .ThenBy(song => song.TitleOrPath)
            .Take(500)
            .ToList();
    }

    private static string SearchText(SongItem song, string mode)
    {
        return mode switch
        {
            "Artist" => song.ArtistOrUnknown,
            "Album" => song.AlbumOrUnknown,
            "Title" => song.TitleOrPath,
            "Filename" => song.Path,
            _ => $"{song.ArtistOrUnknown} {song.AlbumOrUnknown} {song.TitleOrPath} {song.Path}"
        };
    }

    private static IReadOnlyList<SongItem> MergeSearchResults(IReadOnlyList<SongItem> localResults, IReadOnlyList<SongItem> mpdResults)
    {
        var byPath = new Dictionary<string, SongItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in localResults)
        {
            byPath[song.Path] = song;
        }

        foreach (var song in mpdResults)
        {
            byPath[song.Path] = song;
        }

        return byPath.Values
            .OrderBy(song => song.ArtistSortText)
            .ThenBy(song => song.AlbumSortText)
            .ThenBy(song => song.TrackSortKey)
            .ThenBy(song => song.TitleOrPath)
            .Take(500)
            .ToList();
    }

    private void ClearSearch()
    {
        SearchTextBox.Clear();
        SearchResults.Clear();
        IsSearchView = false;
        LibraryTreeView.Focus();
        SetLastResult("Search cleared");
    }

    private void FocusNextPane(bool reverse)
    {
        if (PlayerPanel.IsKeyboardFocusWithin)
        {
            if (reverse)
            {
                FocusCurrentQueueSong();
            }
            else
            {
                LibraryTreeView.Focus();
            }
        }
        else if (QueuePane.IsKeyboardFocusWithin)
        {
            if (reverse)
            {
                LibraryTreeView.Focus();
            }
            else
            {
                PlayPauseButton.Focus();
            }
        }
        else
        {
            if (reverse)
            {
                PlayPauseButton.Focus();
            }
            else
            {
                FocusCurrentQueueSong();
            }
        }
    }

    private void TogglePlayerMode()
    {
        _isPlayerMode = !_isPlayerMode;
        LibraryPane.Visibility = _isPlayerMode ? Visibility.Collapsed : Visibility.Visible;
        QueuePane.Visibility = _isPlayerMode ? Visibility.Collapsed : Visibility.Visible;
        PlayPauseButton.Focus();
        SetLastResult(_isPlayerMode ? "Player mode" : "Normal view");
    }

    private void SetLastResult(string message)
    {
        _lastResultStatusLabel.Text = message;
        LiveAnnouncementText.Text = message;
        UpdateStatusBarAutomationName();
        var peer = UIElementAutomationPeer.FromElement(LiveAnnouncementText) ?? UIElementAutomationPeer.CreatePeerForElement(LiveAnnouncementText);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        _miniPlayerWindow?.Announce(message);
    }

    private static string FormatTime(TimeSpan time)
    {
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    private static string BuildNowPlayingStatus(PlayerSnapshot snapshot)
    {
        if (snapshot.CurrentSong is null)
        {
            return $"Now playing: Nothing. Queue: {snapshot.Queue.Count}";
        }

        var positionText = snapshot.CurrentSong.Position >= 0
            ? $"Position {snapshot.CurrentSong.Position + 1} of {snapshot.Queue.Count}"
            : $"Queue: {snapshot.Queue.Count}";

        return $"Now playing: {snapshot.CurrentSong.DisplayText}. {positionText}";
    }

    private void UpdateStatusBarAutomationName()
    {
        _nativeStatusStrip.AccessibleName = $"{_connectionStatusLabel.Text}. {_playbackStatusLabel.Text}. {_nowPlayingStatusLabel.Text}. {_lastResultStatusLabel.Text}.";
        _connectionStatusLabel.AccessibleName = _connectionStatusLabel.Text;
        _playbackStatusLabel.AccessibleName = _playbackStatusLabel.Text;
        _nowPlayingStatusLabel.AccessibleName = _nowPlayingStatusLabel.Text;
        _lastResultStatusLabel.AccessibleName = _lastResultStatusLabel.Text;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e) => ClearSearch();

    private async void SearchTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SearchAsync();
        }
    }

    private async void LibraryTreeView_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.Enter)
        {
            return;
        }

        var node = SelectedLibraryNode();
        var song = SelectedLibrarySong();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            await AddLibraryNodeAsync(node, next: false);
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            await AddLibraryNodeAsync(node, next: true);
        }
        else if (song is not null)
        {
            e.Handled = true;
            await PlayLibrarySongAsync(song);
        }
    }

    private async void LibraryTreeView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        await PlayLibrarySongAsync(SelectedLibrarySong());
    }

    private void LibraryTreeView_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject) is not { } item)
        {
            return;
        }

        item.IsSelected = true;
        item.Focus();
        e.Handled = false;
    }

    private static T? FindAncestor<T>(DependencyObject? source)
        where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T match)
            {
                return match;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private SongItem? SelectedLibraryOrSearchSong()
    {
        return IsSearchView ? SelectedSearchSong() : SelectedLibrarySong();
    }

    private async void PlayLibraryButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSearchView)
        {
            await PlayLibrarySongAsync(SelectedSearchSong());
        }
        else
        {
            await PlayLibraryNodeAsync(SelectedLibraryNode());
        }
    }

    private async void AddLibraryButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSearchView)
        {
            await AddSongAsync(SelectedSearchSong(), next: false);
        }
        else
        {
            await AddLibraryNodeAsync(SelectedLibraryNode(), next: false);
        }
    }

    private async void AddNextLibraryButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSearchView)
        {
            await AddSongAsync(SelectedSearchSong(), next: true);
        }
        else
        {
            await AddLibraryNodeAsync(SelectedLibraryNode(), next: true);
        }
    }

    private async void PlayLibraryMenuItem_Click(object sender, RoutedEventArgs e) => await PlayLibraryNodeAsync(SelectedLibraryNode());
    private async void AddLibraryMenuItem_Click(object sender, RoutedEventArgs e) => await AddLibraryNodeAsync(SelectedLibraryNode(), next: false);
    private async void AddNextLibraryMenuItem_Click(object sender, RoutedEventArgs e) => await AddLibraryNodeAsync(SelectedLibraryNode(), next: true);
    private async void PlaySearchResultMenuItem_Click(object sender, RoutedEventArgs e) => await PlayLibrarySongAsync(SelectedSearchSong());
    private async void AddSearchResultMenuItem_Click(object sender, RoutedEventArgs e) => await AddSongAsync(SelectedSearchSong(), next: false);
    private async void AddNextSearchResultMenuItem_Click(object sender, RoutedEventArgs e) => await AddSongAsync(SelectedSearchSong(), next: true);

    private async void SearchResultsListView_KeyDown(object sender, KeyEventArgs e)
    {
        var song = SelectedSearchSong();
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            await AddSongAsync(song, next: false);
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            await AddSongAsync(song, next: true);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await PlayLibrarySongAsync(song);
        }
    }

    private async void SearchResultsListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        await PlayLibrarySongAsync(SelectedSearchSong());
    }

    private async void QueueListView_KeyDown(object sender, KeyEventArgs e)
    {
        var song = SelectedQueueSong();
        if (song is null)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Enter)
        {
            e.Handled = true;
            await PlayQueueSongAsync();
        }
        else if (key == Key.Delete)
        {
            e.Handled = true;
            await RemoveSelectedQueueSongAsync();
        }
        else if (key == Key.Up && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            e.Handled = true;
            await MoveSelectedQueueSongAsync(song.Position - 1);
        }
        else if (key == Key.Down && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            e.Handled = true;
            await MoveSelectedQueueSongAsync(song.Position + 1);
        }
        else if (key == Key.Home && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            e.Handled = true;
            await MoveSelectedQueueSongAsync(0);
        }
        else if (key == Key.End && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            e.Handled = true;
            await MoveSelectedQueueSongAsync(Queue.Count - 1);
        }
    }

    private async void QueueListView_MouseDoubleClick(object sender, MouseButtonEventArgs e) => await PlayQueueSongAsync();

    private async void RemoveQueueButton_Click(object sender, RoutedEventArgs e) => await RemoveSelectedQueueSongAsync();
    private async void MoveQueueUpButton_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync((SelectedQueueSong()?.Position ?? 0) - 1);
    private async void MoveQueueDownButton_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync((SelectedQueueSong()?.Position ?? 0) + 1);
    private async void MoveQueueTopButton_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync(0);
    private async void MoveQueueBottomButton_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync(Queue.Count - 1);
    private async void ClearQueueButton_Click(object sender, RoutedEventArgs e) => await ClearQueueAsync();

    private async void ConnectMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ConnectionWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _settings = dialog.Settings;
            try
            {
                await ConnectAsync(_settings);
            }
            catch (Exception ex)
            {
                LogService.Log(ex);
                ShowConnectionError(ex);
            }
        }
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e) => Close();

    private async void PreviousMenuItem_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.PreviousAsync, "Previous");
    private async void PlayPauseMenuItem_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.PlayPauseAsync, "Play/Pause");
    private async void StopMenuItem_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.StopAsync, "Stopped");
    private async void NextMenuItem_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.NextAsync, "Next");
    private async void VolumeUpMenuItem_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(async () => await _mpdClient.SetVolumeAsync((int)Math.Min(100, VolumeSlider.Value + 5)), "Volume up");
    private async void VolumeDownMenuItem_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(async () => await _mpdClient.SetVolumeAsync((int)Math.Max(0, VolumeSlider.Value - 5)), "Volume down");

    private async void RemoveQueueMenuItem_Click(object sender, RoutedEventArgs e) => await RemoveSelectedQueueSongAsync();
    private async void MoveQueueUpMenuItem_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync((SelectedQueueSong()?.Position ?? 0) - 1);
    private async void MoveQueueDownMenuItem_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync((SelectedQueueSong()?.Position ?? 0) + 1);
    private async void MoveQueueTopMenuItem_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync(0);
    private async void MoveQueueBottomMenuItem_Click(object sender, RoutedEventArgs e) => await MoveSelectedQueueSongAsync(Queue.Count - 1);
    private async void ClearQueueMenuItem_Click(object sender, RoutedEventArgs e) => await ClearQueueAsync();

    private void FocusLibraryMenuItem_Click(object sender, RoutedEventArgs e) => LibraryTreeView.Focus();
    private void FocusQueueMenuItem_Click(object sender, RoutedEventArgs e) => FocusCurrentQueueSong();
    private void FocusPlayerMenuItem_Click(object sender, RoutedEventArgs e) => PlayPauseButton.Focus();
    private void MiniPlayerMenuItem_Click(object sender, RoutedEventArgs e) => ShowMiniPlayer();
    private void PlayerModeMenuItem_Click(object sender, RoutedEventArgs e) => TogglePlayerMode();

    private void KeyboardShortcutsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "F6 cycles panes. Shift+F6 cycles backward.\nAlt+P focuses the player.\nAlt+L focuses the library.\nAlt+Q focuses the queue's now playing item.\nEnter plays the selected track or queue item.\nCtrl+Enter adds a library/search track to the queue.\nShift+Enter adds a search result next.\nDelete removes a queue item.\nAlt+Up and Alt+Down move a queue item.\nAlt+Home and Alt+End move a queue item to top or bottom.\nF11 toggles player mode.\nCtrl+Alt+Shift+B opens the mini player while BlindBop is focused.",
            "Keyboard Shortcuts",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this, "BlindBop\nA tiny Windows MPD client built around standard accessible controls.", "About BlindBop", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowMiniPlayer()
    {
        if (_miniPlayerWindow is null)
        {
            _miniPlayerWindow = new MiniPlayerWindow(
                async () => await RunMpdActionAsync(_mpdClient.PreviousAsync, "Previous"),
                async () => await RunMpdActionAsync(_mpdClient.PlayPauseAsync, "Play/Pause"),
                async () => await RunMpdActionAsync(_mpdClient.StopAsync, "Stopped"),
                async () => await RunMpdActionAsync(_mpdClient.NextAsync, "Next"),
                async volume => await RunMpdActionAsync(async () => await _mpdClient.SetVolumeAsync(volume), $"Volume {volume}"))
            {
                Owner = this
            };
            _miniPlayerWindow.Closed += (_, _) => _miniPlayerWindow = null;
        }

        _miniPlayerWindow.ApplySnapshot(_lastSnapshot);
        _miniPlayerWindow.Show();
        _miniPlayerWindow.Activate();
    }

    private async void PreviousButton_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.PreviousAsync, "Previous");
    private async void PlayPauseButton_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.PlayPauseAsync, "Play/Pause");
    private async void StopButton_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.StopAsync, "Stopped");
    private async void NextButton_Click(object sender, RoutedEventArgs e) => await RunMpdActionAsync(_mpdClient.NextAsync, "Next");

    private async void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolume || !IsLoaded || !_mpdClient.IsConnected)
        {
            return;
        }

        var volume = (int)Math.Round(e.NewValue);
        await RunMpdActionAsync(async () => await _mpdClient.SetVolumeAsync(volume), $"Volume {volume}");
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F6)
        {
            e.Handled = true;
            FocusNextPane(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
        else if (e.SystemKey == Key.P)
        {
            e.Handled = true;
            PlayPauseButton.Focus();
        }
        else if (e.SystemKey == Key.L)
        {
            e.Handled = true;
            LibraryTreeView.Focus();
        }
        else if (e.SystemKey == Key.Q)
        {
            e.Handled = true;
            FocusCurrentQueueSong();
        }
        else if (e.Key == Key.B &&
                 Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
                 Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) &&
                 Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            ShowMiniPlayer();
        }
        else if (e.Key == Key.F11)
        {
            e.Handled = true;
            TogglePlayerMode();
        }
    }
}
