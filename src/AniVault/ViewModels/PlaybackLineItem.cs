using AniVault.Playback;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AniVault.ViewModels;

internal enum PlaybackLineStatus { Unchecked, Connecting, Reachable, Failed }

internal sealed partial class PlaybackLineItem(NativePlaybackLine line) : ObservableObject
{
    public NativePlaybackLine Line { get; } = line;
    public string SourceName => Line.SourceName;
    public string Label => Line.ChoiceLabel;

    [ObservableProperty] private PlaybackLineStatus _status;
}
