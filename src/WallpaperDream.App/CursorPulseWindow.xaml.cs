using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WallpaperDream.Core.Native;

namespace WallpaperDream.App;

public partial class CursorPulseWindow : Window
{
    private const double WindowSize = 120.0;
    private int _pulseGeneration;

    public CursorPulseWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowInterop.MakeClickThroughOverlay(hwnd);
        };
    }

    public void ShowPulseAt(int screenPixelX, int screenPixelY)
    {
        if (!IsVisible)
        {
            Show();
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (!WindowInterop.MoveWindowCenteredAtPhysicalPixels(hwnd, screenPixelX, screenPixelY))
        {
            // Fallback: convert physical screen pixels to WPF DIPs for the target DPI
            var source = PresentationSource.FromVisual(this);
            double dpiScaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double dpiScaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

            Left = (screenPixelX * dpiScaleX) - (WindowSize / 2.0);
            Top = (screenPixelY * dpiScaleY) - (WindowSize / 2.0);
        }

        int gen = ++_pulseGeneration;
        var dur = TimeSpan.FromMilliseconds(360);
        var growOuter = new DoubleAnimation(20, 96, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var growInner = new DoubleAnimation(10, 62, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var fade = new DoubleAnimation(1.0, 0.0, dur);

        fade.Completed += (_, _) =>
        {
            if (gen == _pulseGeneration)
            {
                Hide();
            }
        };

        OuterRing.BeginAnimation(WidthProperty, growOuter);
        OuterRing.BeginAnimation(HeightProperty, growOuter);
        OuterRing.BeginAnimation(OpacityProperty, fade);

        InnerRing.BeginAnimation(WidthProperty, growInner);
        InnerRing.BeginAnimation(HeightProperty, growInner);
        InnerRing.BeginAnimation(OpacityProperty, fade);
    }
}
