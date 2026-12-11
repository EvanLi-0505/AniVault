namespace AniVault.Playback;

public sealed record DanmakuDisplayOptions(
    bool ShowScrolling = true, bool ShowTop = true, bool ShowBottom = true,
    int FontSize = 20, int Opacity = 100, int ScrollSpeed = 100, int DisplayArea = 55,
    bool AutoLoad = true, bool IncludeRelated = true)
{
    public const int MinimumFontSize = 12;
    public const int MaximumFontSize = 40;
    public const int MinimumScrollSpeed = 50;
    public const int MaximumScrollSpeed = 200;
    public const int MinimumDisplayArea = 10;
    internal const int FixedDuration = 4000;
    internal int ScrollDuration => 700_000 / ScrollSpeed;

    internal DanmakuDisplayOptions Normalized() => this with
    {
        FontSize = Math.Clamp(FontSize, MinimumFontSize, MaximumFontSize),
        Opacity = Math.Clamp(Opacity, 0, 100),
        ScrollSpeed = Math.Clamp(ScrollSpeed, MinimumScrollSpeed, MaximumScrollSpeed),
        DisplayArea = Math.Clamp(DisplayArea, MinimumDisplayArea, 100),
    };

    internal bool Shows(int mode) => mode switch
    {
        1 => ShowScrolling,
        4 => ShowBottom,
        5 => ShowTop,
        _ => false,
    };
}
