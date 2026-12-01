using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AniVault.Playback;
using AniVault.Services;
using LibVLCSharp.Shared;

namespace AniVault.Views;

public partial class NativePlayerWindow : Window
{
    private readonly IPlaybackCatalog _catalog;
    private readonly DispatcherTimer _clock;
    private readonly NativePlaybackEntry _start;
    private readonly ILocalizationService? _loc;
    private LibVLC? _engine;
    private MediaPlayer? _player;
    private NativePlaybackLine? _line;
    private (long Time, long Length, DateTimeOffset Deadline)? _resume;
    private bool _updatingSelection;
    private bool _closed;
    private bool _ended;
    private bool _switching;
    private WindowState? _beforeFullScreen;

    public NativePlayerWindow(NativePlaybackQueue queue, NativePlaybackEntry entry, IPlaybackCatalog catalog)
    {
        _catalog = catalog;
        _start = entry;
        _loc = LocalizationService.Instance;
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

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _clock.Start();
        Episodes.SelectedItem = _start;
    }

    private async void EpisodeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_closed || _updatingSelection || Episodes.SelectedItem is not NativePlaybackEntry entry)
        {
            return;
        }

        var preferred = _line?.SourceName;
        _resume = null;
        NowPlaying.Text = entry.Episode.Title;
        _updatingSelection = true;
        Lines.ItemsSource = entry.Lines;
        Lines.SelectedItem = entry.Lines.FirstOrDefault(l => l.SourceName == preferred) ?? entry.Lines.FirstOrDefault();
        _updatingSelection = false;
        await PlayLineAsync(Lines.SelectedItem as NativePlaybackLine);
    }

    private async void LineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_closed || _updatingSelection || Lines.SelectedItem is not NativePlaybackLine line || line == _line)
        {
            return;
        }

        if (_player is { Time: > 0, Length: > 0 })
        {
            _resume = (_player.Time, _player.Length, DateTimeOffset.UtcNow.AddSeconds(20));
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
            StopPlayer();
            _line = line;
            if (line is null)
            {
                SetStatus("Player.NoLine");
                return;
            }

            if (!await _catalog.IsEnabledAsync() || _closed)
            {
                SetStatus("Playback.Disabled");
                return;
            }

            if (PlaybackCatalog.TryHttpsUrl(line.Stream.Url.OriginalString) is not { } address)
            {
                SetStatus("Player.StreamFailed");
                return;
            }

            if (_engine is null)
            {
                Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
                _engine = new LibVLC("--no-lua", "--no-metadata-network-access", "--no-video-title-show");
            }

            var player = new MediaPlayer(_engine);
            _player = player;
            _ended = false;
            Video.MediaPlayer = player;
            player.Playing += (_, _) => OnPlayerEvent(player, () =>
            {
                SetStatus(null);
                RefreshSubtitles();
            });
            player.EncounteredError += (_, _) => OnPlayerEvent(player, () =>
            {
                _ended = true;
                SetStatus("Player.StreamFailed");
            });
            player.EndReached += (_, _) => OnPlayerEvent(player, () =>
            {
                _ended = true;
                SetStatus("Player.Ended");
            });
            SetStatus("Player.Buffering");
            using var media = new LibVLCSharp.Shared.Media(_engine, address);
            if (!player.Play(media))
            {
                _ended = true;
                SetStatus("Player.StreamFailed");
            }
        }
        catch (Exception ex) when (ex is VLCException or DllNotFoundException
                                   or EntryPointNotFoundException or BadImageFormatException)
        {
            SetStatus("Player.EngineFailed");
        }
        finally
        {
            Lines.IsEnabled = Episodes.IsEnabled = true;
            _switching = false;
            UpdatePlaybackControls(null, EventArgs.Empty);
        }
    }

    private void OnPlayerEvent(MediaPlayer player, Action action) => Dispatcher.BeginInvoke(() =>
    {
        if (!_closed && ReferenceEquals(player, _player))
        {
            action();
        }
    });

    private void UpdatePlaybackControls(object? sender, EventArgs e)
    {
        var player = _player;
        var length = Math.Max(0, player?.Length ?? 0);
        var time = Math.Max(0, player?.Time ?? 0);
        if (_resume is { } resume)
        {
            if (DateTimeOffset.UtcNow > resume.Deadline)
            {
                _resume = null;
            }
            else if (player is { IsSeekable: true } && length > 0)
            {
                _resume = null;
                if (NativePlaybackQueues.CanResume(resume.Time, resume.Length, length))
                {
                    player.Time = resume.Time;
                }
            }
        }

        Seek.IsEnabled = player is { IsSeekable: true } && length > 0;
        if (!Seek.IsMouseCaptureWithin)
        {
            Seek.Maximum = Math.Max(1, length);
            Seek.Value = Math.Min(time, length);
        }

        Clock.Text = $"{FormatTime(time)} / {FormatTime(length)}";
        PlayPause.Content = Text(player?.IsPlaying == true ? "Player.Pause" : "Player.Play");
        PlayPause.IsEnabled = player is not null && !_switching;
        Previous.IsEnabled = !_switching && Episodes.SelectedIndex > 0;
        Next.IsEnabled = !_switching && Episodes.SelectedIndex >= 0 && Episodes.SelectedIndex < Episodes.Items.Count - 1;
    }

    private static string FormatTime(long milliseconds)
    {
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        return duration.TotalHours >= 1 ? duration.ToString(@"h\:mm\:ss") : duration.ToString(@"mm\:ss");
    }

    private async void PlayPauseClicked(object sender, RoutedEventArgs e)
    {
        if (_switching || _player is not { } player)
        {
            return;
        }

        if (_ended)
        {
            _resume = null;
            await PlayLineAsync(_line);
        }
        else if (player.IsPlaying)
        {
            player.SetPause(true);
        }
        else if (await _catalog.IsEnabledAsync() && ReferenceEquals(player, _player))
        {
            player.SetPause(false);
        }
        else
        {
            SetStatus("Playback.Disabled");
        }
    }

    private void SeekPointerUp(object sender, MouseButtonEventArgs e) => SeekToSlider();
    private void SeekKeyUp(object sender, KeyEventArgs e) => SeekToSlider();

    private void SeekToSlider()
    {
        if (_player is { IsSeekable: true } player)
        {
            _resume = null;
            player.Time = (long)Seek.Value;
        }
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_player is { } player)
        {
            player.Volume = (int)e.NewValue;
        }
    }

    private void SpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_player is { } player && Speed.SelectedItem is double speed)
        {
            player.SetRate((float)speed);
        }
    }

    private void RefreshSubtitles()
    {
        if (_player is not { } player)
        {
            return;
        }

        player.Volume = (int)Volume.Value;
        if (Speed.SelectedItem is double speed)
        {
            player.SetRate((float)speed);
        }

        var current = player.Spu;
        Subtitles.ItemsSource = player.SpuDescription;
        Subtitles.SelectedValue = current;
    }

    private void SubtitlesOpened(object? sender, EventArgs e) => RefreshSubtitles();

    private void SubtitleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_player is { } player && Subtitles.SelectedValue is int id)
        {
            player.SetSpu(id);
        }
    }

    private void PreviousClicked(object sender, RoutedEventArgs e) => Episodes.SelectedIndex--;
    private void NextClicked(object sender, RoutedEventArgs e) => Episodes.SelectedIndex++;

    private void TogglePanel(object sender, RoutedEventArgs e)
        => SourcePanel.Visibility = SourcePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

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

    private void OnPlayerKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11 || (e.Key == Key.Escape && _beforeFullScreen is not null))
        {
            ChangeFullScreen();
            e.Handled = true;
        }
    }

    private void SetStatus(string? key) => Status.Text = key is null ? string.Empty : Text(key);
    private string Text(string key) => _loc?.Text(key) ?? key;

    private void StopPlayer()
    {
        var player = _player;
        _player = null;
        Video.MediaPlayer = null;
        if (player is not null)
        {
            player.Stop();
            player.Dispose();
        }
        Subtitles.ItemsSource = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _clock.Stop();
        StopPlayer();
        _engine?.Dispose();
        base.OnClosed(e);
    }
}
