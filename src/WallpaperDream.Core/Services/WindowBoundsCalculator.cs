using WallpaperDream.Core.Models;

namespace WallpaperDream.Core.Services;

public static class WindowBoundsCalculator
{
    public readonly record struct PixelRect(int Left, int Top, int Width, int Height);
    public readonly record struct WindowPlacementResult(int Left, int Top, int Width, int Height, bool Maximize);

    public static string NormalizeStartupMode(string? mode)
    {
        string? m = mode?.Trim();
        if (string.Equals(m, "Tall", StringComparison.OrdinalIgnoreCase)) return "Tall";
        if (string.Equals(m, "Maximized", StringComparison.OrdinalIgnoreCase)) return "Maximized";
        if (string.Equals(m, "Custom", StringComparison.OrdinalIgnoreCase)) return "Custom";
        if (string.Equals(m, "Default", StringComparison.OrdinalIgnoreCase)) return "Default";
        return "Remember";
    }

    public static WindowPlacementResult ComputePlacement(
        AppConfig config,
        PixelRect targetWorkArea,
        IReadOnlyList<PixelRect> allWorkAreas,
        int minWidth = 920,
        int minHeight = 660)
    {
        string mode = NormalizeStartupMode(config.MainWindowStartupMode);
        return mode switch
        {
            "Maximized" => CenterIn(targetWorkArea, 1180, 880, minWidth, minHeight, maximize: true),
            "Default" => CenterIn(targetWorkArea, 1180, 880, minWidth, minHeight, maximize: false),
            "Tall" => CenterIn(
                targetWorkArea,
                Math.Min(1240, (int)Math.Round(targetWorkArea.Width * 0.92)),
                (int)Math.Round(targetWorkArea.Height * 0.92),
                minWidth,
                minHeight,
                maximize: false),
            "Custom" => CenterIn(
                targetWorkArea,
                config.MainWindowWidth ?? 1220,
                config.MainWindowHeight ?? 1260,
                minWidth,
                minHeight,
                maximize: false),
            _ => ComputeRememberPlacement(config, targetWorkArea, allWorkAreas, minWidth, minHeight)
        };
    }

    private static WindowPlacementResult ComputeRememberPlacement(
        AppConfig config,
        PixelRect targetWorkArea,
        IReadOnlyList<PixelRect> allWorkAreas,
        int minWidth,
        int minHeight)
    {
        if (config.MainWindowWidth is int savedW && savedW > 0 &&
            config.MainWindowHeight is int savedH && savedH > 0 &&
            config.MainWindowLeft is int savedL &&
            config.MainWindowTop is int savedT)
        {
            bool explicitScreen = !string.IsNullOrWhiteSpace(config.MainWindowTargetScreen) &&
                                  !string.Equals(config.MainWindowTargetScreen, "Auto", StringComparison.OrdinalIgnoreCase);

            if (!explicitScreen)
            {
                var savedRect = new PixelRect(savedL, savedT, savedW, savedH);
                foreach (var area in allWorkAreas)
                {
                    if (IntersectsAtLeast(savedRect, area, 120, 80))
                    {
                        return ClampToWorkArea(savedL, savedT, savedW, savedH, area, minWidth, minHeight, config.MainWindowMaximized);
                    }
                }

                return CenterIn(targetWorkArea, savedW, savedH, minWidth, minHeight, config.MainWindowMaximized);
            }

            int centerX = savedL + savedW / 2;
            int centerY = savedT + savedH / 2;
            bool centerInTarget = centerX >= targetWorkArea.Left &&
                                  centerX <= targetWorkArea.Left + targetWorkArea.Width &&
                                  centerY >= targetWorkArea.Top &&
                                  centerY <= targetWorkArea.Top + targetWorkArea.Height;

            return centerInTarget
                ? ClampToWorkArea(savedL, savedT, savedW, savedH, targetWorkArea, minWidth, minHeight, config.MainWindowMaximized)
                : CenterIn(targetWorkArea, savedW, savedH, minWidth, minHeight, config.MainWindowMaximized);
        }

        int freshW = Math.Min(1220, (int)Math.Round(targetWorkArea.Width * 0.92));
        int freshH = Math.Min(1200, (int)Math.Round(targetWorkArea.Height * 0.88));
        return CenterIn(targetWorkArea, freshW, freshH, minWidth, minHeight, maximize: false);
    }

    private static WindowPlacementResult CenterIn(
        PixelRect area,
        int desiredWidth,
        int desiredHeight,
        int minWidth,
        int minHeight,
        bool maximize)
    {
        int effMinW = Math.Min(minWidth, area.Width);
        int effMinH = Math.Min(minHeight, area.Height);
        int w = Math.Clamp(desiredWidth, effMinW, area.Width);
        int h = Math.Clamp(desiredHeight, effMinH, area.Height);
        int left = area.Left + (area.Width - w) / 2;
        int top = area.Top + (area.Height - h) / 2;
        return new WindowPlacementResult(left, top, w, h, maximize);
    }

    private static WindowPlacementResult ClampToWorkArea(
        int left,
        int top,
        int desiredWidth,
        int desiredHeight,
        PixelRect area,
        int minWidth,
        int minHeight,
        bool maximize)
    {
        int effMinW = Math.Min(minWidth, area.Width);
        int effMinH = Math.Min(minHeight, area.Height);
        int w = Math.Clamp(desiredWidth, effMinW, area.Width);
        int h = Math.Clamp(desiredHeight, effMinH, area.Height);
        int maxLeft = area.Left + area.Width - w;
        int maxTop = area.Top + area.Height - h;
        int clampedLeft = Math.Clamp(left, area.Left, Math.Max(area.Left, maxLeft));
        int clampedTop = Math.Clamp(top, area.Top, Math.Max(area.Top, maxTop));
        return new WindowPlacementResult(clampedLeft, clampedTop, w, h, maximize);
    }

    private static bool IntersectsAtLeast(PixelRect a, PixelRect b, int minOverlapW, int minOverlapH)
    {
        int overlapW = Math.Min(a.Left + a.Width, b.Left + b.Width) - Math.Max(a.Left, b.Left);
        int overlapH = Math.Min(a.Top + a.Height, b.Top + b.Height) - Math.Max(a.Top, b.Top);
        return overlapW >= minOverlapW && overlapH >= minOverlapH;
    }
}
