using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using AniVault.Playback;
using LibVLCSharp.Shared;

namespace AniVault.Views;

public partial class NativePlayerWindow
{
    private NativePlaybackSession? _networkSession;
    private (long Bytes, long Timestamp)? _networkSample;
    private long _lastNetworkRead;
    private bool _readingNetwork;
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

    private async Task<IPrecachedMedia?> TryPrecacheAsync(Uri address, PlaybackStream stream, bool allowed)
    {
        if (IsOffline || _precache is null || PrecacheMode.IsChecked != true)
        {
            PrecacheState.Text = string.Empty;
            return null;
        }
        IPrecachedMedia? input = null;
        if (allowed)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                // Preparing the disk cache may touch a slow drive.
                input = await Task.Run(() => _precache.OpenAsync(address, stream, deadline.Token), deadline.Token);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or OperationCanceledException
                or InvalidDataException or ArgumentException)
            {
                // Direct playback is still available.
            }
        }
        if (!_closed)
        {
            PrecacheState.Text = Text(input is null ? "Player.PrecacheFallback" : "Player.PrecacheActive");
        }
        return input;
    }

    private void ToggleNetwork(object sender, RoutedEventArgs e)
    {
        TogglePanel(NetworkPanel);
        NetworkSpeed.Text = Text(MonitorNetwork.IsChecked == true ? "Player.NetworkWaiting" : "Player.NetworkOff");
        _networkSample = null;
    }

    private void MonitorNetworkChanged(object sender, RoutedEventArgs e)
    {
        NetworkSpeed.Text = Text(MonitorNetwork.IsChecked == true ? "Player.NetworkWaiting" : "Player.NetworkOff");
        _networkSample = null;
    }

    private async void SampleNetwork(NativePlaybackSession? session)
    {
        if (IsOffline || MonitorNetwork.IsChecked != true || !NetworkPanel.IsVisible || session is null || _readingNetwork
            || Stopwatch.GetElapsedTime(_lastNetworkRead) < TimeSpan.FromSeconds(1))
        {
            return;
        }
        _lastNetworkRead = Stopwatch.GetTimestamp();
        _readingNetwork = true;
        try
        {
            var bytes = session.Cache?.BytesReceived ?? await session.InvokeAsync(static player =>
            {
                using var media = player.Media;
                return (long?)media?.Statistics.ReadBytes;
            });
            if (_closed || !ReferenceEquals(session, _session) || MonitorNetwork.IsChecked != true || bytes is null)
            {
                return;
            }
            if (ReferenceEquals(session, _networkSession) && _networkSample is { } previous)
            {
                var elapsed = Stopwatch.GetElapsedTime(previous.Timestamp, _lastNetworkRead).TotalSeconds;
                var bits = Math.Max(0, ((long)bytes.Value - previous.Bytes) * 8 / elapsed);
                NetworkSpeed.Text = bits >= 1_000_000 ? Format("Player.NetworkMb", bits / 1_000_000)
                    : bits >= 1000 ? Format("Player.NetworkKb", bits / 1000) : Format("Player.NetworkB", bits);
            }
            else
            {
                NetworkSpeed.Text = Text("Player.NetworkWaiting");
            }
            _networkSession = session;
            _networkSample = (bytes.Value, _lastNetworkRead);
        }
        catch (Exception ex) when (ex is VLCException or InvalidOperationException or OperationCanceledException)
        {
            if (!_closed && ReferenceEquals(session, _session))
            {
                NetworkSpeed.Text = Text("Player.NetworkWaiting");
            }
        }
        finally
        {
            _readingNetwork = false;
        }
    }
}
