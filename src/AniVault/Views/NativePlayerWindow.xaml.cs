using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using AniVault.Playback;
using AniVault.Services;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using System.Windows.Automation;

namespace AniVault.Views;

public partial class NativePlayerWindow : Window
{
    private readonly IPlaybackCatalog _catalog;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _clock;
    private readonly NativePlaybackEntry _start;
    private readonly ILocalizationService? _loc;
    private readonly ILogger? _logger;
    private readonly List<Task> _retirements = [];
    private LibVLC? _engine;
    private NativePlaybackSession? _session;
    private NativePlaybackLine? _line;
    private Window? _overlayWindow;
    private long? _openingSince;
    private bool _updatingSubtitles;
    private (long Time, long Length, DateTimeOffset Deadline)? _resume;
    private bool _updatingSelection;
    private bool _closed;
    private bool _ended;
    private bool _switching;
    private WindowState? _beforeFullScreen;
    private long _lastPointerActivity = Stopwatch.GetTimestamp();
    private Point? _lastPointerPosition;
    private bool _chromeHidden;

    public NativePlayerWindow(NativePlaybackQueue queue, NativePlaybackEntry entry, IPlaybackCatalog catalog, ILogger? logger = null)
    {
        _catalog = catalog;
        IsOffline = queue.IsOffline;
        _start = entry;
        _loc = LocalizationService.Instance;
        _logger = logger;
        InitializeComponent();
        Title = queue.Title;
        Heading.Text = queue.Title;
        Episodes.ItemsSource = queue.Entries;
        Speed.ItemsSource = new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0 };
        Speed.SelectedItem = 1.0;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _clock.Tick += UpdatePlaybackControls;
        Loaded += OnLoaded;
    }

    public bool IsOffline { get; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _clock.Start();
        Episodes.SelectedItem = _start;
    }

    private void OnOverlayLoaded(object sender, RoutedEventArgs e)
    {
        if (GetWindow(Overlay) is { } window && window != this)
        {
            _overlayWindow = window;
            SyncOverlay();
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        SyncOverlay();
    }

    private void SyncOverlay()
    {
        if (_overlayWindow is not { } overlay || _closed)
        {
            return;
        }

        if (WindowState == WindowState.Minimized && overlay.IsVisible)
        {
            Speed.IsDropDownOpen = false;
            overlay.Hide();
        }
        else if (WindowState != WindowState.Minimized && IsVisible && !overlay.IsVisible)
        {
            overlay.ShowActivated = false;
            overlay.Show();
        }
    }

    private async void EpisodeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_closed || _updatingSelection || Episodes.SelectedItem is not NativePlaybackEntry entry)
        {
            return;
        }

        var preferred = _line;
        _resume = null;
        NowPlaying.Text = entry.Episode.Number is not { } number ? entry.DisplayTitle
            : PlaybackEpisodeTitles.IsNumberOnly(entry.DisplayTitle, number)
                ? Format("Playback.EpisodeFormat", number)
                : Format("Player.EpisodeHeading", number, entry.DisplayTitle);
        _updatingSelection = true;
        var grouped = new ListCollectionView(entry.Lines.ToArray());
        grouped.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NativePlaybackLine.SourceName)));
        Lines.ItemsSource = grouped;
        Lines.SelectedItem = entry.Lines.FirstOrDefault(l => l.SourceName == preferred?.SourceName && l.Stream.Name == preferred?.Stream.Name)
            ?? entry.Lines.FirstOrDefault(l => l.SourceName == preferred?.SourceName)
            ?? entry.Lines.FirstOrDefault();
        _updatingSelection = false;
        await PlayLineAsync(Lines.SelectedItem as NativePlaybackLine);
    }

    private async void LineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_closed || _updatingSelection || Lines.SelectedItem is not NativePlaybackLine line || line == _line)
        {
            return;
        }

        if (_session is { Time: > 0, Length: > 0 } session)
        {
            _resume = (session.Time, session.Length, DateTimeOffset.UtcNow.AddSeconds(30));
        }

        await PlayLineAsync(line);
    }

    private async Task PlayLineAsync(NativePlaybackLine? line)
    {
        if (_switching || _closed)
        {
            return;
        }

        _switching = true;
        Lines.IsEnabled = Episodes.IsEnabled = false;
        try
        {
            RetirePlayer();
            _line = line;
            CurrentLine.Text = line?.Label ?? string.Empty;
            _ended = false;
            if (line is null)
            {
                SetStatus("Player.NoLine");
                return;
            }

            SetStatus("Player.Buffering");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            var address = IsOffline
                ? await Task.Run(() => GetOfflineAddress(line.Stream.Url), deadline.Token).WaitAsync(deadline.Token)
                : await _catalog.ResolveStreamAsync(line.Stream, deadline.Token).WaitAsync(deadline.Token);
            if (_closed)
            {
                return;
            }

            if (address is null)
            {
                FailLine("No playable address");
                return;
            }

            if (_engine is null)
            {
                Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
                _engine = new LibVLC("--no-lua", "--no-metadata-network-access", "--no-video-title-show");
            }

            var engine = _engine;
            var session = new NativePlaybackSession(new MediaPlayer(engine));
            _session = session;
            _openingSince = Stopwatch.GetTimestamp();
            Video.MediaPlayer = session.Player;
            session.Player.Playing += (_, _) => OnPlayerEvent(session, () =>
            {
                RevealChrome();
                ApplyPlaybackPreferences(session);
            });
            session.Player.EncounteredError += (_, _) => OnPlayerEvent(session, () => FailLine("Decoder reported an error"));
            session.Player.EndReached += (_, _) => OnPlayerEvent(session, () =>
            {
                if (_openingSince is not null && session.Time == 0)
                {
                    FailLine("Stream ended before playback started");
                    return;
                }

                RevealChrome();
                _ended = true;
                _openingSince = null;
                SetStatus("Player.Ended");
            });
            _ = StartMediaAsync(session, engine, address, line.Stream);
        }
        catch (Exception ex) when (ex is VLCException or DllNotFoundException
                                   or EntryPointNotFoundException or BadImageFormatException)
        {
            _logger?.LogWarning("VLC startup failed: {Failure}", ex.GetType().Name);
            RetirePlayer();
            _ended = true;
            SetStatus("Player.EngineFailed");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
                                   or InvalidDataException or UnauthorizedAccessException or RegexMatchTimeoutException
                                   or OperationCanceledException)
        {
            if (!_closed)
            {
                FailLine(ex is OperationCanceledException ? "Address lookup timed out" : ex.GetType().Name);
            }
        }
        finally
        {
            _switching = false;
            if (!_closed)
            {
                Lines.IsEnabled = Episodes.IsEnabled = true;
                UpdatePlaybackControls(null, EventArgs.Empty);
            }
        }
    }

    private async Task StartMediaAsync(NativePlaybackSession session, LibVLC engine, Uri address, PlaybackStream stream)
    {
        try
        {
            var started = await session.InvokeAsync(player =>
            {
                using var media = new LibVLCSharp.Shared.Media(engine, address);
                if (stream.Provider == PlaybackProvider.Girigiri)
                {
                    media.AddOption($":http-referrer={stream.Url.GetLeftPart(UriPartial.Authority)}/");
                }

                return player.Play(media);
            });
            if (!started && !_closed && ReferenceEquals(session, _session))
            {
                FailLine("Decoder did not start");
            }
        }
        catch (Exception ex) when (ex is VLCException or IOException or InvalidOperationException or OperationCanceledException)
        {
            if (!_closed && ReferenceEquals(session, _session))
            {
                FailLine(ex.GetType().Name);
            }
        }
    }

    private void FailLine(string reason)
    {
        var name = _line?.Label ?? Text("Player.Sources");
        _logger?.LogWarning("Playback line {Line} failed: {Reason}", name, reason);
        RetirePlayer();
        _ended = true;
        RevealChrome();
        Status.Text = IsOffline ? Text("Playback.CacheMissing") : Format("Player.LineFailed", name);
    }

    private void OnPlayerEvent(NativePlaybackSession session, Action action) => Dispatcher.BeginInvoke(() =>
    {
        if (!_closed && ReferenceEquals(session, _session))
        {
            action();
        }
    });

    private void UpdatePlaybackControls(object? sender, EventArgs e)
    {
        var session = _session;
        var playing = session?.IsPlaying == true;
        var length = session?.Length ?? 0;
        var time = session?.Time ?? 0;
        if (_openingSince is { } start)
        {
            if (time > 0)
            {
                _openingSince = null;
                SetStatus(null);
            }
            else if (Stopwatch.GetElapsedTime(start) >= TimeSpan.FromSeconds(12))
            {
                FailLine("No playback progress within 12 seconds");
                return;
            }
        }
        else if (playing && session is not null && Stopwatch.GetElapsedTime(session.LastProgress) >= TimeSpan.FromSeconds(18))
        {
            FailLine("Playback stalled for 18 seconds");
            return;
        }
        var usingControls = Seek.IsMouseCaptureWithin || Volume.IsMouseCaptureWithin
            || Speed.IsDropDownOpen;
        var idle = Stopwatch.GetElapsedTime(_lastPointerActivity) >= TimeSpan.FromSeconds(2);
        SetChromeHidden(playing && _openingSince is null && !_switching && !usingControls && idle);
        if (_resume is { } resume)
        {
            if (DateTimeOffset.UtcNow > resume.Deadline)
            {
                _resume = null;
            }
            else if (session is { IsPlaying: true, IsSeekable: true } && length > 0 && time >= 500)
            {
                _resume = null;
                if (NativePlaybackQueues.CanResume(resume.Time, resume.Length, length))
                {
                    _ = RunNativeAsync(session, player => player.Time = resume.Time);
                }
            }
        }

        Seek.IsEnabled = session is { IsSeekable: true } && length > 0;
        if (!Seek.IsMouseCaptureWithin)
        {
            Seek.Maximum = Math.Max(1, length);
            Seek.Value = Math.Min(time, length);
        }

        Clock.Text = $"{FormatTime(time)} / {FormatTime(length)}";
        PlayIcon.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PauseIcon.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        var action = Text(playing ? "Player.Pause" : "Player.Play");
        AutomationProperties.SetName(PlayPause, action);
        PlayPause.ToolTip = action;
        PlayPause.IsEnabled = !_switching && _openingSince is null && (session is not null || _ended && _line is not null);
        Previous.IsEnabled = !_switching && Episodes.SelectedIndex > 0;
        Next.IsEnabled = !_switching && Episodes.SelectedIndex >= 0 && Episodes.SelectedIndex < Episodes.Items.Count - 1;
    }

    private static string FormatTime(long milliseconds)
    {
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        return duration.TotalHours >= 1 ? duration.ToString(@"h\:mm\:ss") : duration.ToString(@"mm\:ss");
    }

    private async void PlayPauseClicked(object sender, RoutedEventArgs e) => await TogglePlaybackAsync();

    private async void OnVideoClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RevealChrome();
        await TogglePlaybackAsync();
    }

    private async Task TogglePlaybackAsync()
    {
        if (_switching || _openingSince is not null)
        {
            return;
        }

        if (_ended)
        {
            _resume = null;
            await PlayLineAsync(_line);
        }
        else if (_session is { IsPlaying: true } playing)
        {
            await RunNativeAsync(playing, player => player.SetPause(true));
            RevealChrome();
        }
        else if (_session is { } session && (IsOffline || await _catalog.IsEnabledAsync()) && ReferenceEquals(session, _session))
        {
            await RunNativeAsync(session, player => player.SetPause(false));
        }
    }

    private void SeekPointerUp(object sender, MouseButtonEventArgs e) => SeekToSlider();
    private void SeekKeyUp(object sender, KeyEventArgs e) => SeekToSlider();

    private void SeekToSlider()
    {
        if (_session is { IsSeekable: true } session)
        {
            _resume = null;
            var position = (long)Seek.Value;
            _ = RunNativeAsync(session, player => player.Time = position);
        }
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_session is { } session && _openingSince is null)
        {
            var volume = (int)e.NewValue;
            _ = RunNativeAsync(session, player => player.Volume = volume);
        }
    }

    private void SpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_session is { } session && _openingSince is null && Speed.SelectedItem is double speed)
        {
            _ = RunNativeAsync(session, player => player.SetRate((float)speed));
        }
    }

    private void ApplyPlaybackPreferences(NativePlaybackSession session)
    {
        var volume = (int)Volume.Value;
        var speed = Speed.SelectedItem is double value ? (float)value : 1f;
        _ = RunNativeAsync(session, player =>
        {
            player.Volume = volume;
            player.SetRate(speed);
        });
        if (SubtitlePanel.Visibility == Visibility.Visible)
        {
            _ = RefreshSubtitlesAsync();
        }
    }

    private sealed record SubtitleChoice(int Id, string Name);

    private async void ToggleSubtitles(object sender, RoutedEventArgs e)
    {
        TogglePanel(SubtitlePanel);
        if (SubtitlePanel.Visibility == Visibility.Visible)
        {
            await RefreshSubtitlesAsync();
        }
    }

    private async Task RefreshSubtitlesAsync()
    {
        Subtitles.ItemsSource = null;
        if (_session is not { } session)
        {
            SubtitleMessage.Text = Text("Player.NoSubtitles");
            return;
        }

        SubtitleMessage.Text = Text("Player.LoadingSubtitles");
        try
        {
            var tracks = await session.InvokeAsync(player => (Tracks: player.SpuDescription, Current: player.Spu))
                .WaitAsync(TimeSpan.FromSeconds(3), _lifetime.Token);
            if (!ReferenceEquals(session, _session) || _closed)
            {
                return;
            }

            var available = tracks.Tracks.Where(track => track.Id >= 0).Select(track =>
                new SubtitleChoice(track.Id, string.IsNullOrWhiteSpace(track.Name)
                    ? Format("Player.SubtitleTrack", track.Id) : track.Name)).ToArray();
            SubtitleMessage.Text = available.Length == 0 ? Text("Player.NoSubtitles") : string.Empty;
            if (available.Length > 0)
            {
                _updatingSubtitles = true;
                Subtitles.ItemsSource = available.Prepend(new SubtitleChoice(-1, Text("Player.SubtitlesOff"))).ToArray();
                Subtitles.SelectedValue = tracks.Current;
                _updatingSubtitles = false;
            }
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or VLCException or InvalidOperationException)
        {
            if (!_closed && ReferenceEquals(session, _session))
            {
                SubtitleMessage.Text = Text("Player.SubtitlesUnavailable");
            }
        }
    }

    private void SubtitleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingSubtitles && _session is { } session && Subtitles.SelectedValue is int id)
        {
            _ = RunNativeAsync(session, player => player.SetSpu(id));
        }
    }

    private void PreviousClicked(object sender, RoutedEventArgs e) => Episodes.SelectedIndex--;
    private void NextClicked(object sender, RoutedEventArgs e) => Episodes.SelectedIndex++;

    private void ToggleSources(object sender, RoutedEventArgs e) => TogglePanel(SourcePanel);

    private void ToggleEpisodes(object sender, RoutedEventArgs e) => TogglePanel(EpisodePanel);

    private void TogglePanel(UIElement panel)
    {
        var show = panel.Visibility != Visibility.Visible;
        SourcePanel.Visibility = show && panel == SourcePanel ? Visibility.Visible : Visibility.Collapsed;
        EpisodePanel.Visibility = show && panel == EpisodePanel ? Visibility.Visible : Visibility.Collapsed;
        SubtitlePanel.Visibility = show && panel == SubtitlePanel ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleFullScreen(object sender, RoutedEventArgs e) => ChangeFullScreen();

    private void ChangeFullScreen()
    {
        if (_beforeFullScreen is { } previous)
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = previous;
            _beforeFullScreen = null;
        }
        else
        {
            _beforeFullScreen = WindowState;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }

        FullButton.Content = Text(_beforeFullScreen is null ? "Player.FullScreen" : "Player.ExitFullScreen");
    }

    private async void OnPlayerKey(object sender, KeyEventArgs e)
    {
        RevealChrome();
        if (e.Key == Key.F11 || (e.Key == Key.Escape && _beforeFullScreen is not null))
        {
            ChangeFullScreen();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && Keyboard.FocusedElement is not
                 (System.Windows.Controls.Primitives.ButtonBase or Slider or ComboBox or ListBoxItem))
        {
            e.Handled = true;
            await TogglePlaybackAsync();
        }
    }

    private void OnPlayerPointerMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(Overlay);
        if (position != _lastPointerPosition)
        {
            _lastPointerPosition = position;
            RevealChrome();
        }
    }

    private void RevealChrome()
    {
        _lastPointerActivity = Stopwatch.GetTimestamp();
        SetChromeHidden(false);
    }

    private void SetChromeHidden(bool hidden)
    {
        if (_chromeHidden == hidden)
        {
            return;
        }

        _chromeHidden = hidden;
        var state = hidden ? Visibility.Hidden : Visibility.Visible;
        ChromeHeader.Visibility = ChromeAside.Visibility = ChromeFooter.Visibility = state;
        Cursor = Overlay.Cursor = hidden ? Cursors.None : Cursors.Arrow;
    }

    private void SetStatus(string? key) => Status.Text = key is null ? string.Empty : Text(key);
    private string Text(string key) => _loc?.Text(key) ?? key;
    private string Format(string key, params object[] args) => _loc?.Format(key, args) ?? string.Join(" · ", args);

    private static Uri? GetOfflineAddress(Uri address) => address.IsAbsoluteUri && address.IsFile && !address.IsUnc
        && File.Exists(address.LocalPath)
        && (!address.LocalPath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) || OfflineHls.IsLocalPlaylist(address.LocalPath))
        ? address
        : null;

    private async Task RunNativeAsync(NativePlaybackSession session, Action<MediaPlayer> action)
    {
        try
        {
            await session.InvokeAsync(player =>
            {
                action(player);
                return true;
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException)
        {
            _logger?.LogWarning("Playback command failed: {Failure}", ex.GetType().Name);
        }
    }

    private void RetirePlayer()
    {
        var session = _session;
        _session = null;
        _openingSince = null;
        Video.MediaPlayer = null;
        if (session is not null)
        {
            _retirements.RemoveAll(task => task.IsCompletedSuccessfully);
            _retirements.Add(ReleaseAsync(session));
        }
        Subtitles.ItemsSource = null;
        SubtitleMessage.Text = Text("Player.NoSubtitles");
    }

    private async Task ReleaseAsync(NativePlaybackSession session)
    {
        try { await session.RetireAsync().ConfigureAwait(false); }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException)
        {
            _logger?.LogWarning("VLC cleanup failed: {Failure}", ex.GetType().Name);
        }
    }

    private async Task ReleaseEngineAsync(LibVLC engine, Task[] retirements)
    {
        try
        {
            await Task.WhenAll(retirements).ConfigureAwait(false);
            await Task.Run(engine.Dispose).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException)
        {
            _logger?.LogWarning("VLC engine cleanup failed: {Failure}", ex.GetType().Name);
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closed)
        {
            return;
        }

        _closed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        _clock.Stop();
        RetirePlayer();
        Video.Dispose();
        if (_engine is { } engine)
        {
            _ = ReleaseEngineAsync(engine, _retirements.ToArray());
        }
    }
}
