using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;
using AniVault.Playback;
using AniVault.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AniVault.Views;

public partial class NativePlayerWindow
{
    private readonly IDanmakuSource? _danmaku;
    private readonly IDanmakuSettingsService? _danmakuSettings;
    private DispatcherTimer? _danmakuClock;
    private CancellationTokenSource? _commentImport;
    private bool _attemptedAutoComments;
    private bool _attemptedBilibiliTitleMatch;
    private DanmakuTrack? _commentTrack;
    private readonly Dictionary<NativePlaybackEntry, DanmakuTrack> _episodeComments = [];

    private void ToggleDanmaku(object sender, RoutedEventArgs e) => TogglePanel(DanmakuPanel);

    private async Task RestoreDanmakuSettingsAsync()
    {
        if (_danmakuSettings is null)
        {
            return;
        }
        try { await _danmakuSettings.LoadAsync(); }
        catch (Exception ex) { _logger?.LogWarning(ex, "Could not restore danmaku display settings."); }
    }

    private async void ImportDanmaku(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = Text("Player.DanmakuXmlFilter"), CheckFileExists = true };
        if (picker.ShowDialog(_overlayWindow ?? this) == true)
        {
            var gamer = Path.GetExtension(picker.FileName).Equals(".json", StringComparison.OrdinalIgnoreCase);
            await LoadDanmakuAsync(ct => Task.Run<Stream?>(() =>
            {
                var file = new FileInfo(picker.FileName);
                if (file.Length > DanmakuTrack.MaxDocumentSize)
                {
                    throw new InvalidDataException("Danmaku XML exceeds the size limit.");
                }
                return file.OpenRead();
            }, ct), gamer: gamer);
        }
    }

    private async void FetchDanmaku(object sender, RoutedEventArgs e)
    {
        if (_danmaku is null || !long.TryParse(CommentCid.Text.Trim(), out var cid) || cid <= 0)
        {
            DanmakuStatus.Text = Text("Player.DanmakuInvalidCid");
            return;
        }
        await LoadDanmakuAsync(async ct => await _danmaku.FetchBilibiliAsync(cid, ct), cid);
    }

    private void TryLoadEpisodeDanmaku()
    {
        var provider = _line?.Source?.Provider;
        if (provider is null or PlaybackProvider.None)
        {
            provider = _line?.Stream.Provider ?? PlaybackProvider.None;
        }
        var canMatchBilibiliTitle = provider is PlaybackProvider.Xifan or PlaybackProvider.Girigiri;
        if (IsOffline || _closed || _session is null || _openingSince is not null
            || _danmaku is null || _danmakuSettings?.Current is not { AutoLoad: true } options
            || ShowComments.IsChecked != true || _commentImport is not null || _commentTrack is not null
            || (_attemptedAutoComments && (!canMatchBilibiliTitle || _attemptedBilibiliTitleMatch))
            || Episodes.SelectedItem is not NativePlaybackEntry entry)
        {
            return;
        }
        _attemptedAutoComments = true;
        _attemptedBilibiliTitleMatch |= canMatchBilibiliTitle;
        _ = LoadDanmakuAsync(ct => _danmaku.FetchForEpisodeAsync(_queue, entry, options.IncludeRelated, ct, provider.Value));
    }

    private async Task LoadDanmakuAsync(Func<CancellationToken, Task<Stream?>> open, long? manualCid = null, bool gamer = false)
    {
        if (_closed || Episodes.SelectedItem is not NativePlaybackEntry entry)
        {
            return;
        }
        _commentImport?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _commentImport = cancellation;
        FetchComments.IsEnabled = false;
        DanmakuStatus.Text = Text("Player.DanmakuLoading");
        try
        {
            var track = await Task.Run(async () =>
            {
                await using var input = await open(cancellation.Token).ConfigureAwait(false);
                return input is null ? null : gamer ? DanmakuTrack.ReadGamer(input, cancellation.Token)
                    : DanmakuTrack.Read(input, cancellation.Token);
            }, cancellation.Token);
            if (!cancellation.IsCancellationRequested && !_closed && ReferenceEquals(entry, Episodes.SelectedItem))
            {
                if (track is null || track.Count == 0)
                {
                    DanmakuStatus.Text = Text("Player.DanmakuNoMatch");
                    return;
                }
                if (_episodeComments.Count >= 4 && !_episodeComments.ContainsKey(entry))
                {
                    _episodeComments.Remove(_episodeComments.Keys.First());
                }
                _episodeComments[entry] = _commentTrack = track;
                DanmakuStatus.Text = Format("Player.DanmakuLoaded", track.Count);
                RefreshCommentTimer();
                if (manualCid is { } cid && _danmaku is not null)
                {
                    try { await _danmaku.RememberBilibiliAsync(_queue, entry, cid, cancellation.Token); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger?.LogWarning("Could not remember the Bilibili episode mapping ({Failure}).", ex.GetType().Name);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or HttpRequestException or XmlException or JsonException or InvalidOperationException or OperationCanceledException
            or ArgumentException)
        {
            if (!cancellation.IsCancellationRequested && !_closed)
            {
                DanmakuStatus.Text = Text("Player.DanmakuFailed");
            }
        }
        finally
        {
            if (ReferenceEquals(_commentImport, cancellation))
            {
                _commentImport = null;
                FetchComments.IsEnabled = true;
            }
        }
    }

    private void ClearEpisodeDanmaku()
    {
        _commentImport?.Cancel();
        _commentImport = null;
        FetchComments.IsEnabled = true;
        _attemptedAutoComments = false;
        _attemptedBilibiliTitleMatch = false;
        _commentTrack = Episodes.SelectedItem is NativePlaybackEntry entry
            ? _episodeComments.GetValueOrDefault(entry) : null;
        CommentCid.Clear();
        DanmakuStatus.Text = _commentTrack is { } track ? Format("Player.DanmakuLoaded", track.Count) : string.Empty;
        RefreshCommentTimer();
    }

    private void ShowDanmakuChanged(object sender, RoutedEventArgs e)
    {
        RefreshCommentTimer();
        TryLoadEpisodeDanmaku();
    }
    private void DanmakuDensityChanged(object sender, SelectionChangedEventArgs e) => DrawComments();

    private void RefreshCommentTimer()
    {
        if (_commentTrack is null || ShowComments.IsChecked != true)
        {
            _danmakuClock?.Stop();
            Comments.ShowFrame(null, DanmakuDensity.Medium, 0);
            return;
        }
        if (_danmakuClock is null)
        {
            _danmakuClock = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _danmakuClock.Tick += (_, _) => DrawComments();
        }
        _danmakuClock.Start();
        DrawComments();
    }

    private void DrawComments()
    {
        if (_commentTrack is null || _session is not { } session || _openingSince is not null || ShowComments.IsChecked != true)
        {
            Comments?.ShowFrame(null, DanmakuDensity.Medium, 0);
            return;
        }
        var pending = PendingSeekPosition;
        var time = pending ?? session.Time;
        if (pending is null && session.IsPlaying && Speed.SelectedItem is double rate)
        {
            time += (long)(Math.Min(250, Stopwatch.GetElapsedTime(session.LastProgress).TotalMilliseconds) * rate);
        }
        Comments.ShowFrame(_commentTrack, (DanmakuDensity)Math.Clamp(Density.SelectedIndex, 0, 3), time);
    }

    private void StopDanmaku()
    {
        _commentImport?.Cancel();
        _danmakuClock?.Stop();
    }
}
