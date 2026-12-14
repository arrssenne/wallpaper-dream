using System.Runtime.InteropServices;

namespace WallpaperDream.Core.Native;

public static class WindowInterop
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int SwRestore = 9;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private const uint SwpNosize = 0x0001;
    private const uint SwpNozorder = 0x0004;
    private const uint SwpNoactivate = 0x0010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    public static void EnableDarkTitleBar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int dark = 1;
        if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
        }
    }

    public static void MakeClickThroughOverlay(IntPtr hwnd)
    {
        int exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExTransparent | WsExToolWindow | WsExNoActivate);
    }

    public static void BringToFrontReliable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;

        if (IsIconic(hwnd))
        {
            ShowWindow(hwnd, SwRestore);
        }
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != hwnd)
        {
            uint fgThread = GetWindowThreadProcessId(fg, out _);
            uint curThread = GetCurrentThreadId();
            if (fgThread != curThread)
            {
                AttachThreadInput(curThread, fgThread, true);
                SetForegroundWindow(hwnd);
                AttachThreadInput(curThread, fgThread, false);
                return;
            }
        }
        SetForegroundWindow(hwnd);
    }

    public static bool IsFullscreenAppActive()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) == 0 &&
                   (state == QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY ||
                    state == QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN);
        }
        catch
        {
            return false;
        }
    }

    public static bool MoveWindowCenteredAtPhysicalPixels(IntPtr hwnd, int centerPixelX, int centerPixelY)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!GetWindowRect(hwnd, out var rect)) return false;

        int left = centerPixelX - (rect.Right - rect.Left) / 2;
        int top = centerPixelY - (rect.Bottom - rect.Top) / 2;
        return SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0, SwpNosize | SwpNozorder | SwpNoactivate);
    }

    public static bool GetWindowBoundsPhysicalPixels(IntPtr hwnd, out int left, out int top, out int width, out int height)
    {
        left = top = width = height = 0;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect)) return false;

        left = rect.Left;
        top = rect.Top;
        width = Math.Max(0, rect.Right - rect.Left);
        height = Math.Max(0, rect.Bottom - rect.Top);
        return width > 0 && height > 0;
    }

    public static bool SetWindowBoundsPhysicalPixels(IntPtr hwnd, int left, int top, int width, int height)
    {
        if (hwnd == IntPtr.Zero || width <= 0 || height <= 0) return false;
        return SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, SwpNozorder | SwpNoactivate);
    }

    public static bool MoveFileToRecycleBin(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        try
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FoDelete,
                pFrom = Path.GetFullPath(path) + "\0\0",
                fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi
            };
            int res = SHFileOperation(ref op);
            return res == 0 && !op.fAnyOperationsAborted && !File.Exists(path);
        }
        catch
        {
            return false;
        }
    }
}
