using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AniVault.Metadata;
using AniVault.Controls;
using AniVault.Playback;
using AniVault.Services;
using AniVault.ViewModels;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using System.Windows.Automation;
using Geometry = System.Windows.Media.Geometry;

namespace AniVault.Views;

public partial class NativePlayerWindow : Window
{
    private const long KeyboardSeekStepMilliseconds = 5_000;

    private readonly IPlaybackCatalog _catalog;
    private readonly IPlaybackLauncher _browser;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _clock;
    private readonly DispatcherTimer _videoClickTimer;
    private int _videoClicks;
    private Point _videoClickAnchor;
    private long _videoClickStarted;
    private readonly NativePlaybackEntry _start;
    private readonly NativePlaybackQueue _queue;
    private readonly Dictionary<PlaybackSource, PlaybackResult> _loadedSources = new();
    private CancellationTokenSource? _selectionRequest;
    private PlaybackLineItem? _lookupItem;
    private readonly ILocalizationService? _loc;
    private readonly ILogger? _logger;
    private Task _retirement = Task.CompletedTask;
    private readonly TaskCompletionSource _windowHidden = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _windowClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private LibVLC? _engine;
    private NativePlaybackSession? _session;
    private NativePlaybackLine? _line;
    private NativePlaybackLine? _initialLine;
    private Uri? _initialUncachedAddress;
    private Uri? _activeAddress;
    private PlaybackLineItem? _lineItem;
    private Window? _overlayWindow;
    private long? _openingSince;
    private bool _mediaBufferObserved;
    private bool _updatingSubtitles;
    private (long Time, long Length, DateTimeOffset Deadline)? _resume;
    private (long Position, CancellationTokenSource Cancellation)? _pendingSeek;
    private bool _updatingSelection;
    private bool _closed;
    private bool _allowClose;
    private bool _ended;
    private bool _switching;
    private WindowState? _beforeFullScreen;
    private long _lastPointerActivity = Stopwatch.GetTimestamp();
    private Point? _lastPointerPosition;
    private bool _chromeHidden;
    private bool _isLocked;
    private static readonly Geometry OpenLock = Geometry.Parse("M 2,7 H 12 V 14 H 2 Z M 5,7 V 4 A 3,3 0 0 1 11,4");
    private static readonly Geometry ClosedLock = Geometry.Parse("M 2,7 H 12 V 14 H 2 Z M 4,7 V 4 A 3,3 0 0 1 10,4 V 7");

    public NativePlayerWindow(NativePlaybackQueue queue, NativePlaybackEntry entry, IPlaybackCatalog catalog,
        IPlaybackLauncher browser, ILogger? logger = null, IDanmakuSource? danmaku = null, IOnlinePrecache? precache = null,
        IDanmakuSettingsService? danmakuSettings = null)
    {
        _catalog = catalog;
        _browser = browser;
        IsOffline = queue.IsOffline;
        _start = entry;
        _queue = queue;
        _loc = LocalizationService.Instance;
        _logger = logger;
        _danmaku = danmaku;
        _danmakuSettings = danmakuSettings;
        _precache = precache;
        InitializeComponent();
        if (_danmakuSettings is not null)
        {
            Comments.SetBinding(DanmakuOverlay.OptionsProperty, new Binding(nameof(IDanmakuSettingsService.Current))
            {
                Source = _danmakuSettings,
            });
        }
        SeekPreview.PlacementTarget = Seek;
        OnlineDanmaku.Visibility = IsOffline || danmaku is null ? Visibility.Collapsed : Visibility.Visible;
        NetworkButton.Visibility = IsOffline ? Visibility.Collapsed : Visibility.Visible;
        PrecacheHint.Visibility = PrecacheMode.Visibility = precache is null ? Visibility.Collapsed : Visibility.Visible;
        LockIcon.Data = OpenLock;
        Title = queue.Title;
        Heading.Text = queue.Title;
        Episodes.ItemsSource = queue.Entries;
        Speed.ItemsSource = new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0 };
        Speed.SelectedItem = 1.0;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _clock.Tick += UpdatePlaybackControls;
        _videoClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _videoClickTimer.Tick += ConfirmVideoClick;
        Loaded += OnLoaded;
    }

    public bool IsOffline { get; }
    internal bool IsClosing => _closed;
    internal Task WhenHidden => _windowHidden.Task;
    internal Task WhenClosed => _windowClosed.Task;
    internal Func<NativePlayerWindow, NativePlaybackEntry, NativePlaybackLine, Uri?, CancellationToken, Task<bool>>? RecoverPlaybackAsync { get; init; }

    internal void RestorePlaybackState(NativePlayerWindow previous, NativePlaybackLine line, Uri? uncachedAddress)
    {
        _initialLine = line;
        _initialUncachedAddress = uncachedAddress;
        _resume = previous._resume;
        foreach (var (source, result) in previous._loadedSources)
        {
            _loadedSources[source] = result;
        }
        Volume.Value = previous.Volume.Value;
        Speed.SelectedItem = previous.Speed.SelectedItem;
        PinButton.IsChecked = previous.Topmost;
        UpdateTopmost();
        var bounds = previous.RestoreBounds;
        if (!bounds.IsEmpty)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
        }
        WindowState = previous._beforeFullScreen ?? previous.WindowState;
        if (previous._beforeFullScreen is not null)
        {
            ChangeFullScreen();
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _clock.Start();
        Episodes.IsEnabled = false;
        await RestorePrecacheModeAsync();
        await RestoreDanmakuSettingsAsync();
        if (!_closed)
        {
            Episodes.IsEnabled = true;
            Episodes.SelectedItem = _start;
        }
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

        var initialLine = _initialLine;
        var preferred = initialLine ?? _line;
        var uncachedAddress = _initialUncachedAddress;
        _initialLine = null;
        _initialUncachedAddress = null;
        if (initialLine is null)
        {
            _resume = null;
        }
        ClearEpisodeDanmaku();
        NowPlaying.Text = entry.Episode.Number is not { } number ? entry.DisplayTitle
            : PlaybackEpisodeTitles.IsNumberOnly(entry.DisplayTitle, number)
                ? Format("Playback.EpisodeFormat", number)
                : Format("Player.EpisodeHeading", number, entry.DisplayTitle);
        var selected = PopulateLines(entry, preferred, initialLine);
        await PlayLineAsync(selected?.Line, allowPrecache: uncachedAddress is null, resolvedAddress: uncachedAddress);
    }

    private PlaybackLineItem? PopulateLines(NativePlaybackEntry entry, NativePlaybackLine? preferred, NativePlaybackLine? initialLine = null)
    {
        var available = NativePlaybackQueues.WithLoadedSources(_queue, entry, _loadedSources);
        _updatingSelection = true;
        var items = available.Lines.Select(line => line == _lineItem?.Line ? _lineItem! : new PlaybackLineItem(line))
            .Concat(available.Presets.Select(preset => new PlaybackLineItem(preset, Text("Playback.OpenBrowser"), Text("Player.LookupSource"))))
            .ToArray();
        var grouped = new ListCollectionView(items);
        grouped.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PlaybackLineItem.SourceName)));
        Lines.ItemsSource = grouped;
        var selected = items.FirstOrDefault(item => initialLine is not null && item.Line == initialLine)
            ?? items.FirstOrDefault(item => item.Line is { } line
                && item.SourceName == preferred?.SourceName && line.Stream.Name == preferred?.Stream.Name)
            ?? items.FirstOrDefault(item => item.Line is not null && item.SourceName == preferred?.SourceName)
            ?? items.FirstOrDefault(item => item.Line is not null);
        Lines.SelectedItem = selected;
        _updatingSelection = false;
        return selected;
    }

    private async void LineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_closed || _updatingSelection || Lines.SelectedItem is not PlaybackLineItem selected)
        {
            return;
        }

        if (selected.Line is not { } line)
        {
            _updatingSelection = true;
            Lines.SelectedItem = _lineItem;
            _updatingSelection = false;
            if (selected.Website is { } website)
            {
                await OpenWebsiteAsync(website);
            }
            else if (selected.SourceToLoad is { } source && Episodes.SelectedItem is NativePlaybackEntry entry)
            {
                await LoadSourceAsync(source, entry, selected);
            }
            return;
        }

        if (line == _line && (_switching || _session is not null))
        {
            if (!_switching)
            {
                _selectionRequest?.Cancel();
            }
            return;
        }

        if (_session is { Time: > 0, Length: > 0 } session)
        {
            _resume = (session.Time, session.Length, DateTimeOffset.UtcNow.AddSeconds(30));
        }

        await PlayLineAsync(line);
    }

    private CancellationTokenSource BeginSelectionRequest(PlaybackLineItem? lookupItem = null)
    {
        var previous = _selectionRequest;
        var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _selectionRequest = request;
        ClearLookupProgress();
        _lookupItem = lookupItem;
        _switching = lookupItem is null;
        previous?.Cancel();
        return request;
    }

    private void ClearLookupProgress()
    {
        if (_lookupItem is { Status: PlaybackLineStatus.Connecting } item)
        {
            item.Status = PlaybackLineStatus.Unchecked;
        }
        _lookupItem = null;
    }

    private void FinishSelectionRequest(CancellationTokenSource request)
    {
        if (!ReferenceEquals(_selectionRequest, request))
        {
            return;
        }
        _selectionRequest = null;
        ClearLookupProgress();
        _switching = false;
        if (!_closed)
        {
            UpdatePlaybackControls(null, EventArgs.Empty);
        }
    }

    private async Task LoadSourceAsync(PlaybackSource source, NativePlaybackEntry entry, PlaybackLineItem item)
    {
        if (_closed || ReferenceEquals(_lookupItem, item) && _selectionRequest?.IsCancellationRequested == false)
        {
            return;
        }

        var wasOpeningLine = _switching;
        using var request = BeginSelectionRequest(item);
        if (wasOpeningLine)
        {
            SetLineStatus(PlaybackLineStatus.Unchecked);
            _ended = _line is not null;
            SetStatus(null);
        }
        item.Status = PlaybackLineStatus.Connecting;
        try
        {
            var results = await _catalog.SearchAsync([source], _queue.Title, request.Token,
                _queue.LookupAliases, _queue.LibraryId, reuseRecent: true, allowBrowserRetry: false, requiredEpisode: entry.Episode.Number);
            request.Token.ThrowIfCancellationRequested();
            _loadedSources[source] = results.FirstOrDefault() ?? new PlaybackResult(source, [], [], Failed: true);
            if (ReferenceEquals(Episodes.SelectedItem, entry))
            {
                PopulateLines(entry, _line, _line);
            }
            if (ReferenceEquals(Episodes.SelectedItem, entry) && _loadedSources[source].AccessFailure is { } failure)
            {
                Status.Text = failure.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                    ? Format("Playback.SourceRateLimited", failure.RetryAt.LocalDateTime)
                    : Text("Playback.SourceBrowserRequired");
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
            {
                item.Status = PlaybackLineStatus.Failed;
                _logger?.LogWarning("Playback source lookup failed with {Failure}.", ex.GetType().Name);
            }
        }
        finally { FinishSelectionRequest(request); }
    }

    private async Task PlayLineAsync(NativePlaybackLine? line, bool allowPrecache = true, Uri? resolvedAddress = null,
        bool allowBrowserRetry = false)
    {
        if (_closed)
        {
            return;
        }

        using var request = BeginSelectionRequest();
        var token = request.Token;
        var phase = "StreamAddress";
        var phaseStart = Stopwatch.GetTimestamp();
        try
        {
            var retiring = RetirePlayerAsync();
            if (_lineItem?.Status == PlaybackLineStatus.Connecting)
            {
                _lineItem.Status = PlaybackLineStatus.Unchecked;
            }
            _lineItem = Lines.SelectedItem as PlaybackLineItem;
            _line = line;
            EpisodeWebsite.Visibility = Visibility.Collapsed;
            CurrentLine.Text = line?.Label ?? string.Empty;
            _ended = false;
            if (line is null)
            {
                SetStatus("Player.NoLine");
                return;
            }

            SetLineStatus(PlaybackLineStatus.Connecting);
            SetStatus("Player.Buffering");
            try
            {
                await retiring.WaitAsync(TimeSpan.FromSeconds(5), token);
            }
            catch (TimeoutException)
            {
                _logger?.LogWarning("VLC did not release its video surface within five seconds of switching.");
                if (!token.IsCancellationRequested && Episodes.SelectedItem is NativePlaybackEntry entry
                    && RecoverPlaybackAsync is { } recover && await recover(this, entry, line, resolvedAddress, token))
                {
                    return;
                }
                token.ThrowIfCancellationRequested();
                _ended = true;
                SetLineStatus(PlaybackLineStatus.Failed);
                SetStatus("Player.StoppingPrevious");
                return;
            }
            token.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            phaseStart = Stopwatch.GetTimestamp();
            var address = resolvedAddress ?? (IsOffline
                ? await Task.Run(() => GetOfflineAddress(line.Stream.Url), deadline.Token).WaitAsync(deadline.Token)
                : await _catalog.ResolveStreamAsync(line.Stream, deadline.Token, allowBrowserRetry).WaitAsync(deadline.Token));
            token.ThrowIfCancellationRequested();

            if (address is null)
            {
                LogPlaybackStage(phase, phaseStart, "NoAddress");
                FailLine("No playable address");
                return;
            }
            LogPlaybackStage(phase, phaseStart, "Resolved");
            phase = "MediaConnection";
            phaseStart = Stopwatch.GetTimestamp();

            Video.ApplyTemplate();
            if (Video.Template?.FindName("PART_PlayerHost", Video) is not HwndHost { Handle: var handle }
                || handle == IntPtr.Zero)
            {
                FailLine("Embedded video surface has no HWND", "Player.SurfaceUnavailable");
                return;
            }

            var cached = await TryPrecacheAsync(address, line.Stream, allowPrecache, token);
            if (token.IsCancellationRequested)
            {
                if (cached is not null)
                {
                    await Task.Run(cached.Dispose);
                }
                return;
            }

            NativePlaybackSession session;
            try
            {
                if (_engine is null)
                {
                    Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
                    _engine = new LibVLC("--no-lua", "--no-metadata-network-access", "--no-video-title-show");
                }
                session = new NativePlaybackSession(new MediaPlayer(_engine) { EnableKeyInput = false }, cached,
                    isAdaptive: address.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                if (cached is not null)
                {
                    await Task.Run(cached.Dispose);
                }
                throw;
            }
            _session = session;
            _activeAddress = address;
            _openingSince = Stopwatch.GetTimestamp();
            _mediaBufferObserved = false;
            Video.MediaPlayer = session.Player;
            if (session.Player.Hwnd != handle)
            {
                FailLine("VLC did not attach to the embedded video surface", "Player.SurfaceUnavailable");
                return;
            }
            var firstBuffer = 0;
            session.Player.Buffering += (_, args) =>
            {
                if (args.Cache > 0 && Interlocked.Exchange(ref firstBuffer, 1) == 0)
                {
                    OnPlayerEvent(session, () => MarkMediaBuffer(phaseStart));
                }
            };
            session.Player.Playing += (_, _) => OnPlayerEvent(session, () =>
            {
                MarkMediaBuffer(phaseStart);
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
            _ = StartMediaAsync(session, _engine, address, line.Stream);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is VLCException or DllNotFoundException
                                   or EntryPointNotFoundException or BadImageFormatException)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }
            LogPlaybackStage("VlcDecode", phaseStart, ex.GetType().Name);
            _logger?.LogWarning("VLC startup failed: {Failure}", ex.GetType().Name);
            _ = RetirePlayerAsync();
            _ended = true;
            SetLineStatus(PlaybackLineStatus.Failed);
            SetStatus("Player.EngineFailed");
        }
        catch (ProviderAccessException ex)
        {
            if (!token.IsCancellationRequested)
            {
                LogPlaybackStage(phase, phaseStart, FormattableString.Invariant($"HTTP {(int)ex.StatusCode!}"));
                ShowProviderFailure(ex);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
                                   or InvalidDataException or UnauthorizedAccessException or RegexMatchTimeoutException
                                   or OperationCanceledException)
        {
            if (!token.IsCancellationRequested)
            {
                var reason = ex switch
                {
                    OperationCanceledException => "Address lookup timed out",
                    HttpRequestException { StatusCode: { } status } => FormattableString.Invariant($"HTTP {(int)status}"),
                    _ => ex.GetType().Name,
                };
                LogPlaybackStage(phase, phaseStart, reason);
                FailLine(reason);
            }
        }
        finally
        {
            FinishSelectionRequest(request);
        }
    }

    private void MarkMediaBuffer(long started)
    {
        if (!_mediaBufferObserved)
        {
            _mediaBufferObserved = true;
            LogPlaybackStage("MediaConnection", started, "Buffering");
        }
    }

    private void LogPlaybackStage(string stage, long started, string outcome)
        => _logger?.LogInformation("Playback {Stage} {Source} {Outcome} in {ElapsedMs:F0} ms.",
            stage, _line?.SourceName, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds);

    private void ShowProviderFailure(ProviderAccessException failure)
    {
        FailLine(FormattableString.Invariant($"HTTP {(int)failure.StatusCode!}"), "Playback.SourceBrowserRequired",
            allowCacheFallback: false);
        if (failure.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var seconds = Math.Max(1, (long)Math.Ceiling((failure.RetryAt - DateTimeOffset.UtcNow).TotalSeconds));
            Status.Text = Format("Player.RateLimited", seconds);
        }
    }

    private async Task StartMediaAsync(NativePlaybackSession session, LibVLC engine, Uri address, PlaybackStream stream)
    {
        try
        {
            var started = await session.InvokeAsync(player =>
            {
                using var media = session.Cache is { } caching ? new LibVLCSharp.Shared.Media(engine, caching.Input)
                    : new LibVLCSharp.Shared.Media(engine, address);
                if (stream.Provider == PlaybackProvider.Girigiri || WebsiteEpisodes.HasDirectLines(stream.Provider))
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

    private void FailLine(string reason, string? statusKey = null, bool allowCacheFallback = true)
    {
        var name = _line?.Label ?? Text("Player.Sources");
        _logger?.LogWarning("Playback line {Line} failed: {Reason}", name, reason);
        if (_openingSince is { } opening)
        {
            LogPlaybackStage(_mediaBufferObserved ? "VlcDecode" : "MediaConnection", opening, reason);
        }
        if (allowCacheFallback && _session?.Cache is PrecachedMediaInput { AccessFailure: { } providerFailure })
        {
            ShowProviderFailure(providerFailure);
            return;
        }
        if (allowCacheFallback && _session is { Cache: not null } cached && _line is { } current && !_switching)
        {
            if (cached.Time > 0 && cached.Length > 0)
            {
                _resume = (cached.Time, cached.Length, DateTimeOffset.UtcNow.AddSeconds(30));
            }
            _ = PlayLineAsync(current, allowPrecache: false, resolvedAddress: _activeAddress);
            return;
        }
        _ = RetirePlayerAsync();
        _ended = true;
        RevealChrome();
        SetLineStatus(PlaybackLineStatus.Failed);
        Status.Text = statusKey is not null ? Text(statusKey)
            : IsOffline ? Text("Playback.CacheMissing") : Format("Player.LineFailed", name);
        EpisodeWebsite.Visibility = !IsOffline && _line is { } line && HasEpisodeWebsite(line.Stream)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetLineStatus(PlaybackLineStatus status)
    {
        if (_lineItem is { } item)
        {
            item.Status = status;
        }
    }

    private async void OpenEpisodeWebsite(object sender, RoutedEventArgs e)
    {
        if (_line is not { } line || !HasEpisodeWebsite(line.Stream))
        {
            return;
        }

        await OpenWebsiteAsync(line.Stream.Url);
    }

    private static bool HasEpisodeWebsite(PlaybackStream stream)
        => stream.Provider is PlaybackProvider.Xifan or PlaybackProvider.Girigiri
           || WebsiteEpisodes.HasDirectLines(stream.Provider);

    private async Task OpenWebsiteAsync(Uri address)
    {
        try
        {
            if (!await _browser.OpenAsync(address))
            {
                SetStatus("Playback.OpenFailed");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus("Playback.OpenFailed");
        }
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
                LogPlaybackStage("VlcDecode", start, "TimeAdvanced");
                _openingSince = null;
                SetLineStatus(PlaybackLineStatus.Reachable);
                SetStatus(null);
                TryLoadEpisodeDanmaku();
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
        var usingControls = Seek.IsMouseOver || Seek.IsMouseCaptureWithin || Volume.IsMouseCaptureWithin || Speed.IsDropDownOpen
            || SourcePanel.IsMouseOver || EpisodePanel.IsMouseOver || SubtitlePanel.IsMouseOver
            || DanmakuPanel.IsVisible || NetworkPanel.IsVisible;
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
                    _ = SeekSessionAsync(session, resume.Time);
                }
            }
        }

        Seek.IsEnabled = session is { IsSeekable: true } && length > 0;
        if (!Seek.IsMouseCaptureWithin)
        {
            Seek.Maximum = Math.Max(1, length);
            Seek.Value = Math.Min(PendingSeekPosition ?? time, length);
        }

        Clock.Text = $"{FormatTime(time)} / {FormatTime(length)}";
        SampleNetwork(session);
        if (SeekPreview.IsOpen)
        {
            SeekCurrentTime.Text = Format("Player.SeekCurrent", FormatTime(time));
        }
        PlayIcon.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PauseIcon.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        var action = Text(playing ? "Player.Pause" : "Player.Play");
        AutomationProperties.SetName(PlayPause, action);
        PlayPause.ToolTip = action;
        PlayPause.IsEnabled = !_switching && _openingSince is null && (session is not null || _ended && _line is not null);
        Previous.IsEnabled = Episodes.SelectedIndex > 0;
        Next.IsEnabled = Episodes.SelectedIndex >= 0 && Episodes.SelectedIndex < Episodes.Items.Count - 1;
    }

    private static string FormatTime(long milliseconds)
    {
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        return duration.TotalHours >= 1 ? duration.ToString(@"h\:mm\:ss") : duration.ToString(@"mm\:ss");
    }

    private async void PlayPauseClicked(object sender, RoutedEventArgs e)
    {
        _videoClickTimer.Stop();
        _videoClicks = 0;
        await TogglePlaybackAsync();
    }

    private void OnVideoClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isLocked)
        {
            return;
        }
        Overlay.Focus();
        RevealChrome();
        var point = e.GetPosition(Overlay);
        if (_videoClicks == 0 || (point - _videoClickAnchor).Length > 24
            || Stopwatch.GetElapsedTime(_videoClickStarted) > TimeSpan.FromMilliseconds(640))
        {
            _videoClicks = 0;
            _videoClickAnchor = point;
            _videoClickStarted = Stopwatch.GetTimestamp();
        }
        _videoClickTimer.Stop();
        if (++_videoClicks == 3)
        {
            _videoClicks = 0;
            ChangeFullScreen();
            return;
        }
        _videoClickTimer.Start();
    }

    private async void ConfirmVideoClick(object? sender, EventArgs e)
    {
        _videoClickTimer.Stop();
        var clicks = _videoClicks;
        _videoClicks = 0;
        if (clicks == 1)
        {
            await TogglePlaybackAsync();
        }
    }

    private async Task TogglePlaybackAsync(bool allowWhileLocked = false)
    {
        if (_closed || (_isLocked && !allowWhileLocked) || _switching || _openingSince is not null)
        {
            return;
        }

        if (_ended)
        {
            ShowPlaybackFeedback(playing: true);
            _resume = null;
            await PlayLineAsync(_line, allowBrowserRetry: true);
        }
        else if (_session is { IsPlaying: true } playing)
        {
            ShowPlaybackFeedback(playing: false);
            await RunNativeAsync(playing, player => player.SetPause(true));
            RevealChrome();
        }
        else if (_session is { } session && (IsOffline || await _catalog.IsEnabledAsync())
                 && (allowWhileLocked || !_isLocked) && ReferenceEquals(session, _session))
        {
            ShowPlaybackFeedback(playing: true);
            await RunNativeAsync(session, player => player.SetPause(false));
        }
    }

    private void ShowPlaybackFeedback(bool playing)
    {
        FeedbackPlay.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        FeedbackPause.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PlaybackFeedback.BeginAnimation(OpacityProperty, new DoubleAnimation(0.78, 0, TimeSpan.FromMilliseconds(650))
        {
            FillBehavior = FillBehavior.Stop,
        });
    }

    private void ToggleTopmost(object sender, RoutedEventArgs e) => UpdateTopmost();

    private void UpdateTopmost()
    {
        Topmost = PinButton.IsChecked == true;
        var label = Text(Topmost ? "Player.Unpin" : "Player.Pin");
        PinButton.ToolTip = label;
        AutomationProperties.SetName(PinButton, label);
    }

    private void ToggleLock(object sender, RoutedEventArgs e)
    {
        _isLocked = !_isLocked;
        LockIcon.Data = _isLocked ? ClosedLock : OpenLock;
        var label = Text(_isLocked ? "Player.Unlock" : "Player.Lock");
        LockButton.ToolTip = label;
        AutomationProperties.SetName(LockButton, label);
        if (_isLocked)
        {
            _videoClickTimer.Stop();
            _videoClicks = 0;
            Speed.IsDropDownOpen = false;
            SourcePanel.Visibility = EpisodePanel.Visibility = SubtitlePanel.Visibility = Visibility.Collapsed;
            DanmakuPanel.Visibility = NetworkPanel.Visibility = Visibility.Collapsed;
            Density.IsDropDownOpen = false;
            PlaybackFeedback.BeginAnimation(OpacityProperty, null);
            Overlay.Focus();
        }
        RevealChrome();
    }

    private void SeekPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (_isLocked || !Seek.IsEnabled || Seek.Template.FindName("PART_Track", Seek) is not Track track
            || track.Thumb.IsMouseOver)
        {
            return;
        }

        // The track does not retain mouse capture on a rail click. Read the pointer
        // before the playback timer can reset the slider value.
        e.Handled = true;
        Seek.Focus();
        SeekPlayback((long)track.ValueFromPoint(e.GetPosition(track)), coalesce: true);
    }

    private void SeekDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!e.Canceled)
        {
            SeekToSlider();
        }
    }

    private void SeekKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            SeekToSlider();
        }
    }

    private void UpdateSeekPreview(object sender, MouseEventArgs e)
    {
        if (_isLocked || !Seek.IsEnabled || _session is not { Length: > 0 } session
            || Seek.Template.FindName("PART_Track", Seek) is not Track track)
        {
            SeekPreview.IsOpen = false;
            return;
        }

        var target = Math.Clamp(track.ValueFromPoint(e.GetPosition(track)), Seek.Minimum, Seek.Maximum);
        SeekTargetTime.Text = Format("Player.SeekTarget", FormatTime((long)target));
        SeekCurrentTime.Text = Format("Player.SeekCurrent", FormatTime(session.Time));
        SeekPreview.HorizontalOffset = Math.Clamp(e.GetPosition(Seek).X - 48, 0, Math.Max(0, Seek.ActualWidth - 110));
        SeekPreview.IsOpen = true;
    }

    private void HideSeekPreview(object sender, MouseEventArgs e) => SeekPreview.IsOpen = false;

    private void SeekToSlider()
    {
        if (!_isLocked)
        {
            SeekPlayback((long)Seek.Value);
        }
    }

    private void SeekPlayback(long position, bool relative = false, bool coalesce = false)
    {
        if (_closed || _switching || _openingSince is not null
            || _session is not { IsSeekable: true, Length: > 0 } session)
        {
            return;
        }

        if (relative)
        {
            // A second key press can arrive before VLC has applied the first seek.
            position += PendingSeekPosition ?? session.Time;
        }
        position = Math.Clamp(position, 0, session.Length);
        _resume = null;
        _ = SeekSessionAsync(session, position, coalesce);
    }

    private long? PendingSeekPosition => _pendingSeek?.Position;

    private async Task SeekSessionAsync(NativePlaybackSession session, long position, bool coalesce = false)
    {
        if (PendingSeekPosition == position)
        {
            return;
        }
        _pendingSeek?.Cancellation.Cancel();
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        _pendingSeek = (position, cancellation);
        if (!Seek.IsMouseCaptureWithin)
        {
            Seek.Value = position;
        }
        DrawComments();
        try
        {
            if (coalesce)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(120), token);
            }
            await RunNativeAsync(session, _ =>
            {
                token.ThrowIfCancellationRequested();
                session.Seek(position);
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_pendingSeek?.Cancellation, cancellation))
            {
                _pendingSeek = null;
                DrawComments();
            }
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
        DanmakuPanel.Visibility = show && panel == DanmakuPanel ? Visibility.Visible : Visibility.Collapsed;
        NetworkPanel.Visibility = show && panel == NetworkPanel ? Visibility.Visible : Visibility.Collapsed;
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

        var fullScreen = _beforeFullScreen is not null;
        EnterFullIcon.Visibility = fullScreen ? Visibility.Collapsed : Visibility.Visible;
        ExitFullIcon.Visibility = fullScreen ? Visibility.Visible : Visibility.Collapsed;
        var label = Text(fullScreen ? "Player.ExitFullScreen" : "Player.FullScreen");
        FullButton.ToolTip = label;
        AutomationProperties.SetName(FullButton, label);
    }

    private async void OnPlayerKey(object sender, KeyEventArgs e)
    {
        if (_isLocked && e.Key is (Key.F11 or Key.Escape or Key.Enter))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F11 || (e.Key == Key.Escape && _beforeFullScreen is not null))
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                ChangeFullScreen();
            }
            return;
        }

        if (e.Key is not (Key.Space or Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None
            || Keyboard.FocusedElement is TextBoxBase || Speed.IsDropDownOpen || Density.IsDropDownOpen)
        {
            return;
        }

        e.Handled = true;
        RevealChrome();
        if (e.Key == Key.Space)
        {
            if (!e.IsRepeat)
            {
                _videoClickTimer.Stop();
                _videoClicks = 0;
                await TogglePlaybackAsync(allowWhileLocked: true);
            }
        }
        else
        {
            SeekPlayback(e.Key == Key.Left ? -KeyboardSeekStepMilliseconds : KeyboardSeekStepMilliseconds, relative: true);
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
        hidden |= _isLocked;
        var lockVisibility = !hidden || _isLocked ? Visibility.Visible : Visibility.Hidden;
        if (_chromeHidden != hidden)
        {
            _chromeHidden = hidden;
            var state = hidden ? Visibility.Hidden : Visibility.Visible;
            ChromeHeader.Visibility = ChromeAside.Visibility = ChromeFooter.Visibility = state;
            if (hidden)
            {
                SeekPreview.IsOpen = false;
            }
        }

        LockButton.Visibility = lockVisibility;
        Cursor = Overlay.Cursor = hidden && !_isLocked ? Cursors.None : Cursors.Arrow;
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

    private Task RetirePlayerAsync()
    {
        var session = _session;
        _session = null;
        _activeAddress = null;
        _openingSince = null;
        _pendingSeek?.Cancellation.Cancel();
        _pendingSeek = null;
        if (session is not null)
        {
            _retirement = ReleaseAsync(session);
        }
        Subtitles.ItemsSource = null;
        SubtitleMessage.Text = Text("Player.NoSubtitles");
        return _retirement;
    }

    private async Task ReleaseAsync(NativePlaybackSession session)
    {
        var started = Stopwatch.GetTimestamp();
        var source = _line?.SourceName;
        var outcome = "Stopped";
        // VLC owns a child window while running, so keep the HWND valid until Stop completes.
        try { await session.StopAsync(); }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException)
        {
            outcome = ex.GetType().Name;
            _logger?.LogWarning("VLC cleanup failed: {Failure}", ex.GetType().Name);
        }
        _logger?.LogInformation("Playback VlcStop {Source} {Outcome} in {ElapsedMs:F0} ms.",
            source, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        if (session.Cache is { } cache)
        {
            _logger?.LogInformation("Playback MediaRanges {Source} {RangeCount} range requests, {Bytes} bytes received.",
                source, cache.RangeRequests, cache.BytesReceived);
        }
        if (ReferenceEquals(Video.MediaPlayer, session.Player))
        {
            Video.MediaPlayer = null;
        }
        try
        {
            await session.DisposeAsync();
        }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning("VLC player disposal failed: {Failure}", ex.GetType().Name);
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (_closed)
        {
            return;
        }
        _closed = true;
        _lifetime.Cancel();
        _clock.Stop();
        StopDanmaku();
        _videoClickTimer.Stop();
        SeekPreview.IsOpen = false;
        var retirement = RetirePlayerAsync();
        _ = Dispatcher.InvokeAsync(() => FinishCloseAsync(retirement));
    }

    private async Task FinishCloseAsync(Task retirement)
    {
        // Hide during shutdown, without destroying the native child window on the UI thread.
        if (IsVisible)
        {
            Hide();
        }
        if (_overlayWindow is { IsVisible: true } overlay)
        {
            overlay.Hide();
        }
        _windowHidden.TrySetResult();
        try
        {
            await retirement.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            _logger?.LogWarning("VLC is still stopping after the player window was hidden.");
            await retirement;
        }
        Video.Dispose();
        _lifetime.Dispose();
        if (_engine is { } engine)
        {
            _ = DisposeEngineAsync(engine);
        }
        _allowClose = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _windowHidden.TrySetResult();
        _windowClosed.TrySetResult();
    }

    private async Task DisposeEngineAsync(LibVLC engine)
    {
        try { await Task.Run(engine.Dispose).ConfigureAwait(false); }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException)
        {
            _logger?.LogWarning("VLC engine cleanup failed: {Failure}", ex.GetType().Name);
        }
    }
}
