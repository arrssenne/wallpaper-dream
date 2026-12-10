using System.Runtime.InteropServices;

namespace WallpaperDream.Core.Native;

[StructLayout(LayoutKind.Sequential)]
public struct NativePoint
{
    public int X;
    public int Y;
}

public static class CursorInterop
{
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    public static (int X, int Y) GetPosition()
    {
        return GetCursorPos(out NativePoint pt) ? (pt.X, pt.Y) : (0, 0);
    }

    /// <summary>
    /// Moves the cursor across monitors, retrying briefly to counter Windows mixed-DPI coordinate jumps.
    /// </summary>
    public static (int X, int Y) SetPositionReliable(int targetX, int targetY)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            SetCursorPos(targetX, targetY);
            if (GetCursorPos(out NativePoint actual) &&
                Math.Abs(actual.X - targetX) <= 2 &&
                Math.Abs(actual.Y - targetY) <= 2)
            {
                return (actual.X, actual.Y);
            }
        }

        return GetPosition();
    }
}
