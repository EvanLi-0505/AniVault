using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using AniVault.Metadata;
using AniVault.Playback;
using LibVLCSharp.Shared;

namespace AniVault.Views;

public partial class NativePlayerWindow
{
    private NativePlaybackSession? _networkSession;
    private (PlaybackTraffic Traffic, long Timestamp)? _networkSample;
    private long _lastNetworkRead;
    private bool _readingNetwork;
    private int _networkGeneration;
    private readonly IOnlinePrecache? _precache;

    private async Task RestorePrecacheModeAsync()
    {
        if (IsOffline || _precache is null)
        {
            return;
        }
        try
        {
            var enabled = await _precache.IsEnabledAsync(_lifetime.Token);
            if (!_closed)
            {
                PrecacheMode.IsChecked = enabled;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            PrecacheState.Text = Text("Player.PrecachePreferenceFailed");
        }
    }

    private async void PrecacheModeChanged(object sender, RoutedEventArgs e)
    {
        if (_precache is null)
        {
            return;
        }
        PrecacheMode.IsEnabled = false;
        try
        {
            await _precache.SetEnabledAsync(PrecacheMode.IsChecked == true, _lifetime.Token);
            PrecacheState.Text = Text("Player.PrecacheNext");
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            PrecacheMode.IsChecked = PrecacheMode.IsChecked != true;
            PrecacheState.Text = Text("Player.PrecachePreferenceFailed");
        }
        finally
        {
            PrecacheMode.IsEnabled = true;
        }
    }

    private async Task<IPrecachedMedia?> TryPrecacheAsync(Uri address, PlaybackStream stream, bool allowed, CancellationToken token)
    {
        if (IsOffline || _precache is null || PrecacheMode.IsChecked != true)
        {
            PrecacheState.Text = string.Empty;
            return null;
        }
        IPrecachedMedia? input = null;
        if (allowed)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                // Preparing the disk cache may touch a slow drive.
                input = await Task.Run(() => _precache.OpenAsync(address, stream, deadline.Token), deadline.Token);
            }
            catch (Exception ex) when (ex is not ProviderAccessException && ex is
                (IOException or HttpRequestException or UnauthorizedAccessException or OperationCanceledException or InvalidDataException or ArgumentException))
            {
                // Direct playback is still available.
            }
        }
        if (!token.IsCancellationRequested)
        {
            PrecacheState.Text = Text(input is null ? "Player.PrecacheFallback" : "Player.PrecacheActive");
        }
        return input;
    }

    private void ToggleNetwork(object sender, RoutedEventArgs e)
    {
        TogglePanel(NetworkPanel);
        if (MonitorNetwork.IsChecked != true)
        {
            NetworkSpeed.Text = Text("Player.NetworkOff");
        }
    }

    private void MonitorNetworkChanged(object sender, RoutedEventArgs e)
    {
        NetworkSpeed.Text = Text(MonitorNetwork.IsChecked == true ? "Player.NetworkWaiting" : "Player.NetworkOff");
        _networkGeneration++;
        _networkSample = null;
    }

    private async void SampleNetwork(NativePlaybackSession? session)
    {
        if (session?.Cache is { TotalBytes: > 0 } buffer)
        {
            var bytes = Math.Min(buffer.BytesReceived, buffer.TotalBytes);
            PrecacheStatus.Visibility = Visibility.Visible;
            PrecacheProgress.Value = 100d * bytes / buffer.TotalBytes;
            PrecacheBytes.Text = Format("Player.PrecacheBytes", bytes / 1048576d, buffer.TotalBytes / 1048576d);
        }
        else
        {
            PrecacheStatus.Visibility = Visibility.Collapsed;
        }
        if (IsOffline || MonitorNetwork.IsChecked != true || session is null || _readingNetwork
            || Stopwatch.GetElapsedTime(_lastNetworkRead) < TimeSpan.FromSeconds(1))
        {
            return;
        }
        _lastNetworkRead = Stopwatch.GetTimestamp();
        _readingNetwork = true;
        var generation = _networkGeneration;
        try
        {
            var traffic = session.Cache is { } cache ? new PlaybackTraffic(cache.BytesReceived, 0)
                : await session.InvokeAsync(static player =>
                {
                    using var media = player.Media;
                    if (media is null)
                    {
                        return default;
                    }
                    var stats = media.Statistics;
                    return new PlaybackTraffic(unchecked((uint)stats.ReadBytes), unchecked((uint)stats.DemuxReadBytes));
                });
            if (_closed || !ReferenceEquals(session, _session) || generation != _networkGeneration)
            {
                return;
            }
            var now = Stopwatch.GetTimestamp();
            if (ReferenceEquals(session, _networkSession) && _networkSample is { } previous)
            {
                var rate = traffic.MeasureSince(previous.Traffic, Stopwatch.GetElapsedTime(previous.Timestamp, now), session.IsAdaptive);
                NetworkSpeed.Text = DescribeRate(rate);
            }
            else
            {
                NetworkSpeed.Text = Text("Player.NetworkWaiting");
            }
            _networkSession = session;
            _networkSample = (traffic, now);
        }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException or OperationCanceledException)
        {
            if (!_closed && ReferenceEquals(session, _session) && generation == _networkGeneration)
            {
                NetworkSpeed.Text = Text("Player.NetworkWaiting");
            }
        }
        finally
        {
            _readingNetwork = false;
        }
    }

    private string DescribeRate(PlaybackRate rate)
    {
        if (rate.Kind == PlaybackRateKind.Unavailable)
        {
            return Text(_openingSince is null ? "Player.NetworkUnavailable" : "Player.NetworkWaiting");
        }
        var bits = rate.BitsPerSecond;
        if (bits == 0)
        {
            return Text(rate.Kind == PlaybackRateKind.Media ? "Player.NetworkMediaIdle" : "Player.NetworkIdle");
        }
        var value = bits >= 1_000_000 ? Format("Player.NetworkMb", bits / 1_000_000)
            : bits >= 1000 ? Format("Player.NetworkKb", bits / 1000) : Format("Player.NetworkB", bits);
        return Format(rate.Kind == PlaybackRateKind.Media ? "Player.NetworkMediaRate" : "Player.NetworkTransferRate", value);
    }
}
