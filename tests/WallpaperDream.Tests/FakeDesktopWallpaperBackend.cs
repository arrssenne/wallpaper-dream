using WallpaperDream.Core.Native;

namespace WallpaperDream.Tests;

internal sealed class FakeDesktopWallpaperBackend : IDesktopWallpaperBackend
{
    public List<NativeMonitorSnapshot> Monitors { get; } =
    [
        new(@"\\?\DISPLAY#MOCK1", @"\\.\DISPLAY1", 0, 0, 2560, 1440, true, null),
        new(@"\\?\DISPLAY#MOCK2", @"\\.\DISPLAY2", 2560, 0, 1080, 1920, false, null),
        new(@"\\?\DISPLAY#MOCK3", @"\\.\DISPLAY3", -1920, 0, 1920, 1080, false, null)
    ];

    public Dictionary<string, string> AppliedWallpapers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public DesktopWallpaperPosition LastPosition { get; private set; } = DesktopWallpaperPosition.Fill;

    public IReadOnlyList<NativeMonitorSnapshot> GetMonitors() => Monitors;

    public void SetWallpaper(string devicePath, string imagePath)
    {
        AppliedWallpapers[devicePath] = imagePath;
    }

    public void SetPosition(DesktopWallpaperPosition position)
    {
        LastPosition = position;
    }
}
