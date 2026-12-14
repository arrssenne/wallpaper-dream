namespace WallpaperDream.Core.Models;

using WallpaperDream.Core.Services;

public sealed class MonitorInfo
{
    public int Index { get; set; }
    public string DevicePath { get; set; } = string.Empty;
    public string GdiName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsPrimary { get; set; }
    public bool IsLocked { get; set; }

    public OrientationKind Orientation =>
        Width > Height ? OrientationKind.Landscape :
        Height > Width ? OrientationKind.Portrait :
        OrientationKind.Square;

    /// <summary>
    /// Original source wallpaper path known by Wallpaper Dream (e.g. the .webp or uncropped file).
    /// </summary>
    public string? CurrentWallpaperPath { get; set; }

    /// <summary>
    /// Actual path currently applied in Windows (may be a rendered cache JPEG/PNG).
    /// </summary>
    public string? WindowsWallpaperPath { get; set; }

    public string ResolutionText => $"{Width}×{Height}";
    public string OrientationLabel => Orientation switch
    {
        OrientationKind.Portrait => Loc.T("Portrait", "Portrait"),
        OrientationKind.Landscape => Loc.T("Landscape", "Paysage"),
        _ => Loc.T("Square", "Carré")
    };
}
