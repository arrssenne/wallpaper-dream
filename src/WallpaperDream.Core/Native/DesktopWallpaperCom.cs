using System.Runtime.InteropServices;

namespace WallpaperDream.Core.Native;

public sealed record NativeMonitorSnapshot(
    string DevicePath,
    string GdiName,
    int X,
    int Y,
    int Width,
    int Height,
    bool IsPrimary,
    string? WindowsWallpaperPath);

public interface IDesktopWallpaperBackend
{
    IReadOnlyList<NativeMonitorSnapshot> GetMonitors();
    void SetWallpaper(string devicePath, string imagePath);
    void SetPosition(DesktopWallpaperPosition position);
}

public enum DesktopWallpaperPosition
{
    Center = 0,
    Tile = 1,
    Stretch = 2,
    Fit = 3,
    Fill = 4,
    Span = 5
}

[Flags]
public enum DesktopSlideshowOptions
{
    ShuffleImages = 0x01
}

public enum DesktopSlideshowDirection
{
    Forward = 0,
    Backward = 1
}

[Flags]
public enum DesktopSlideshowState
{
    Enabled = 0x01,
    Slideshow = 0x02,
    DisabledByRemoteSession = 0x04
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

[ComImport]
[Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDesktopWallpaper
{
    void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

    [PreserveSig]
    int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);

    void GetMonitorDevicePathAt(uint monitorIndex, [MarshalAs(UnmanagedType.LPWStr)] out string monitorID);

    void GetMonitorDevicePathCount(out uint count);

    [PreserveSig]
    int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID, out NativeRect displayRect);

    void SetBackgroundColor(uint color);
    void GetBackgroundColor(out uint color);
    void SetPosition(DesktopWallpaperPosition position);
    void GetPosition(out DesktopWallpaperPosition position);
    void SetSlideshow(IntPtr items);
    void GetSlideshow(out IntPtr items);
    void SetSlideshowOptions(DesktopSlideshowOptions options, uint slideshowTick);
    void GetSlideshowOptions(out DesktopSlideshowOptions options, out uint slideshowTick);
    void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, DesktopSlideshowDirection direction);
    void GetStatus(out DesktopSlideshowState state);
    void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
}

public sealed class WindowsDesktopWallpaperBackend : IDesktopWallpaperBackend
{
    private static readonly Guid DesktopWallpaperClsid = new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");
    private const uint MonitorInfoPrimary = 1;

    private delegate bool EnumMonitorsDelegate(IntPtr hMonitor, IntPtr hdcMonitor, ref NativeRect lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, EnumMonitorsDelegate lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfoEx lpmi);

    private static IDesktopWallpaper CreateDesktopWallpaper()
    {
        var type = Type.GetTypeFromCLSID(DesktopWallpaperClsid)
            ?? throw new InvalidOperationException("Classe COM IDesktopWallpaper introuvable.");
        return (IDesktopWallpaper)(Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("Impossible d'instancier IDesktopWallpaper."));
    }

    private static List<MonitorInfoEx> EnumerateWin32Monitors()
    {
        var list = new List<MonitorInfoEx>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeRect _, IntPtr _) =>
        {
            var info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoW(hMon, ref info))
            {
                list.Add(info);
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public IReadOnlyList<NativeMonitorSnapshot> GetMonitors()
    {
        var gdiMonitors = EnumerateWin32Monitors();
        var com = CreateDesktopWallpaper();
        try
        {
            com.GetMonitorDevicePathCount(out uint count);
            var snapshots = new List<NativeMonitorSnapshot>();
            var matchedGdi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (uint i = 0; i < count; i++)
            {
                com.GetMonitorDevicePathAt(i, out string devicePath);
                if (string.IsNullOrWhiteSpace(devicePath))
                {
                    continue;
                }

                int hrRect = com.GetMonitorRECT(devicePath, out NativeRect rect);
                if (hrRect != 0 || rect.Width <= 0 || rect.Height <= 0)
                {
                    continue;
                }

                string? currentWp = null;
                int hrWp = com.GetWallpaper(devicePath, out string wp);
                if (hrWp == 0 && !string.IsNullOrWhiteSpace(wp))
                {
                    currentWp = wp;
                }

                var gdi = gdiMonitors.FirstOrDefault(m =>
                    m.rcMonitor.Left == rect.Left &&
                    m.rcMonitor.Top == rect.Top &&
                    m.rcMonitor.Right == rect.Right &&
                    m.rcMonitor.Bottom == rect.Bottom);

                string gdiName = !string.IsNullOrWhiteSpace(gdi.szDevice)
                    ? gdi.szDevice
                    : $"DISPLAY_{snapshots.Count + 1}";
                bool isPrimary = (gdi.dwFlags & MonitorInfoPrimary) != 0;
                matchedGdi.Add(gdiName);

                snapshots.Add(new NativeMonitorSnapshot(
                    DevicePath: devicePath,
                    GdiName: gdiName,
                    X: rect.Left,
                    Y: rect.Top,
                    Width: rect.Width,
                    Height: rect.Height,
                    IsPrimary: isPrimary,
                    WindowsWallpaperPath: currentWp));
            }

            // Fallback if any active GDI monitor wasn't matched by RECT
            foreach (var gdi in gdiMonitors)
            {
                if (matchedGdi.Contains(gdi.szDevice))
                {
                    continue;
                }

                int w = gdi.rcMonitor.Width;
                int h = gdi.rcMonitor.Height;
                if (w <= 0 || h <= 0)
                {
                    continue;
                }

                snapshots.Add(new NativeMonitorSnapshot(
                    DevicePath: gdi.szDevice,
                    GdiName: gdi.szDevice,
                    X: gdi.rcMonitor.Left,
                    Y: gdi.rcMonitor.Top,
                    Width: w,
                    Height: h,
                    IsPrimary: (gdi.dwFlags & MonitorInfoPrimary) != 0,
                    WindowsWallpaperPath: null));
            }

            return snapshots;
        }
        finally
        {
            if (Marshal.IsComObject(com))
            {
                Marshal.FinalReleaseComObject(com);
            }
        }
    }

    public void SetWallpaper(string devicePath, string imagePath)
    {
        var com = CreateDesktopWallpaper();
        try
        {
            com.SetWallpaper(devicePath, imagePath);
        }
        finally
        {
            if (Marshal.IsComObject(com))
            {
                Marshal.FinalReleaseComObject(com);
            }
        }
    }

    public void SetPosition(DesktopWallpaperPosition position)
    {
        var com = CreateDesktopWallpaper();
        try
        {
            com.SetPosition(position);
        }
        finally
        {
            if (Marshal.IsComObject(com))
            {
                Marshal.FinalReleaseComObject(com);
            }
        }
    }
}
