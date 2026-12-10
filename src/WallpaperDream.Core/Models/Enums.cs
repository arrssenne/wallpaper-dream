namespace WallpaperDream.Core.Models;

public enum FitMode
{
    Fill,
    Fit,
    Stretch,
    Center
}

public enum OrientationKind
{
    Landscape,
    Portrait,
    Square
}

public enum OrientationFilter
{
    All,
    MatchMonitor,
    LandscapeOnly,
    PortraitOnly
}

public enum CursorWarpMode
{
    Center,
    LastPosition
}

public enum PickerSortMode
{
    DateDesc,
    NameAsc,
    Random
}
