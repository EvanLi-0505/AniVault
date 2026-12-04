using AniVault.Playback;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AniVault.ViewModels;

internal enum PlaybackLineStatus { Unchecked, Connecting, Reachable, Failed, NotLoaded, NeedsConfirmation, NoEpisode, Browser }

internal sealed partial class PlaybackLineItem : ObservableObject
{
    public PlaybackLineItem(NativePlaybackLine line)
    {
        Line = line;
        SourceName = line.SourceName;
        Label = line.ChoiceLabel;
    }

    public PlaybackLineItem(PlaybackPresetInfo preset, string browserLabel, string loadLabel)
    {
        SourceName = preset.SourceName;
        Website = preset.Website;
        SourceToLoad = preset.State is PlaybackPresetState.NotLoaded or PlaybackPresetState.Failed ? preset.Source : null;
        Label = Website is not null ? browserLabel : SourceToLoad is not null ? loadLabel : string.Empty;
        Status = preset.State switch
        {
            PlaybackPresetState.Browser => PlaybackLineStatus.Browser,
            PlaybackPresetState.NeedsConfirmation => PlaybackLineStatus.NeedsConfirmation,
            PlaybackPresetState.NoEpisode => PlaybackLineStatus.NoEpisode,
            PlaybackPresetState.Failed => PlaybackLineStatus.Failed,
            _ => PlaybackLineStatus.NotLoaded,
        };
    }

    public NativePlaybackLine? Line { get; }
    public string SourceName { get; }
    public string Label { get; }
    public Uri? Website { get; }
    public PlaybackSource? SourceToLoad { get; }
    public bool CanSelect => Line is not null || Website is not null || SourceToLoad is not null;

    [ObservableProperty] private PlaybackLineStatus _status;
}
