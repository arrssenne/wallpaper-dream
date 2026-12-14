using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Native;
using Point = System.Windows.Point;

namespace WallpaperDream.App;

public partial class ScreenIdentifyWindow : Window
{
    private static readonly List<ScreenIdentifyWindow> ActiveWindows = [];
    private static DispatcherTimer? _closeTimer;

    private ScreenIdentifyWindow(MonitorInfo monitor)
    {
        InitializeComponent();

        NumberText.Text = monitor.Index.ToString();
        DisplayNameText.Text = monitor.DisplayName;
        DetailsText.Text = $"{monitor.ResolutionText} • {monitor.OrientationLabel}";

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowInterop.MakeClickThroughOverlay(hwnd);
        };

        Closed += (_, _) => ActiveWindows.Remove(this);
    }

    public static void ShowAll(IReadOnlyList<MonitorInfo> monitors, int durationMs = 2600)
    {
        CloseAll();

        if (monitors.Count == 0)
        {
            return;
        }

        foreach (var monitor in monitors)
        {
            var win = new ScreenIdentifyWindow(monitor)
            {
                Opacity = 0
            };
            ActiveWindows.Add(win);
            win.Show();
            win.UpdateLayout();

            CenterOnMonitor(win, monitor);
            // Re-apply once in case moving onto a monitor with a different DPI changed TransformFromDevice.
            CenterOnMonitor(win, monitor);

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            win.BeginAnimation(OpacityProperty, fadeIn);
        }

        _closeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(400, durationMs))
        };
        _closeTimer.Tick += (_, _) => CloseAll();
        _closeTimer.Start();
    }

    public static void CloseAll()
    {
        _closeTimer?.Stop();
        _closeTimer = null;

        if (ActiveWindows.Count == 0)
        {
            return;
        }

        foreach (var win in ActiveWindows.ToArray())
        {
            win.Close();
        }
        ActiveWindows.Clear();
    }

    private static void CenterOnMonitor(ScreenIdentifyWindow win, MonitorInfo monitor)
    {
        win.UpdateLayout();
        int cx = monitor.X + (monitor.Width / 2);
        int cy = monitor.Y + (monitor.Height / 2);
        var hwnd = new WindowInteropHelper(win).Handle;

        if (!WindowInterop.MoveWindowCenteredAtPhysicalPixels(hwnd, cx, cy))
        {
            var transform = PresentationSource.FromVisual(win)?.CompositionTarget?.TransformFromDevice
                            ?? Matrix.Identity;
            Point dipCenter = transform.Transform(new Point(cx, cy));

            win.Left = dipCenter.X - (win.ActualWidth / 2.0);
            win.Top = dipCenter.Y - (win.ActualHeight / 2.0);
        }
    }
}
