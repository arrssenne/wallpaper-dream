using System.Collections.Concurrent;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Native;

namespace WallpaperDream.Core.Services;

public sealed class CursorWarpService
{
    private readonly WallpaperService _wallpaperService;
    private readonly ConcurrentDictionary<string, (int X, int Y)> _lastPosByDevice = new(StringComparer.OrdinalIgnoreCase);

    public event Action<int, int>? CursorWarped;

    public CursorWarpService(WallpaperService wallpaperService)
    {
        _wallpaperService = wallpaperService;
    }

    public IReadOnlyList<MonitorInfo> GetCycleOrder()
    {
        var monitors = _wallpaperService.Monitors;
        if (monitors.Count == 0) return [];

        var customOrder = _wallpaperService.Config.CursorCycleDevicePaths;
        if (customOrder.Count > 0)
        {
            var ordered = new List<MonitorInfo>();
            foreach (string path in customOrder)
            {
                var found = monitors.FirstOrDefault(m =>
                    string.Equals(m.DevicePath, path, StringComparison.OrdinalIgnoreCase));
                if (found is not null && !ordered.Contains(found))
                {
                    ordered.Add(found);
                }
            }
            foreach (var m in monitors.OrderBy(m => m.Index))
            {
                if (!ordered.Contains(m)) ordered.Add(m);
            }
            return ordered;
        }

        return monitors.OrderBy(m => m.Index).ToList();
    }

    public MonitorInfo? ComputeNextMonitor(MonitorInfo? currentMonitor)
    {
        var cycle = GetCycleOrder();
        if (cycle.Count == 0) return null;

        int currentIdx = currentMonitor is null ? -1 : cycle.ToList().FindIndex(m => m.Index == currentMonitor.Index);
        int nextIdx = (currentIdx + 1) % cycle.Count;
        return cycle[nextIdx];
    }

    public MonitorInfo? ComputePreviousMonitor(MonitorInfo? currentMonitor)
    {
        var cycle = GetCycleOrder();
        if (cycle.Count == 0) return null;

        int currentIdx = currentMonitor is null ? 0 : cycle.ToList().FindIndex(m => m.Index == currentMonitor.Index);
        if (currentIdx < 0) currentIdx = 0;
        int prevIdx = (currentIdx - 1 + cycle.Count) % cycle.Count;
        return cycle[prevIdx];
    }

    public MonitorInfo? WarpNext()
    {
        var cycle = GetCycleOrder();
        if (cycle.Count == 0) return null;

        var (curX, curY) = CursorInterop.GetPosition();
        var currentMonitor = FindMonitorContaining(cycle, curX, curY);

        if (currentMonitor is not null)
        {
            _lastPosByDevice[currentMonitor.DevicePath] = (curX, curY);
        }

        var target = ComputeNextMonitor(currentMonitor);
        if (target is null) return null;

        MoveCursorToMonitor(target);
        return target;
    }

    public MonitorInfo? WarpPrevious()
    {
        var cycle = GetCycleOrder();
        if (cycle.Count == 0) return null;

        var (curX, curY) = CursorInterop.GetPosition();
        var currentMonitor = FindMonitorContaining(cycle, curX, curY);

        if (currentMonitor is not null)
        {
            _lastPosByDevice[currentMonitor.DevicePath] = (curX, curY);
        }

        var target = ComputePreviousMonitor(currentMonitor);
        if (target is null) return null;

        MoveCursorToMonitor(target);
        return target;
    }

    public MonitorInfo? WarpToScreen(int screenIndex)
    {
        var target = _wallpaperService.GetMonitor(screenIndex);
        if (target is null) return null;

        var (curX, curY) = CursorInterop.GetPosition();
        var current = FindMonitorContaining(_wallpaperService.Monitors, curX, curY);
        if (current is not null && current.Index != target.Index)
        {
            _lastPosByDevice[current.DevicePath] = (curX, curY);
        }

        MoveCursorToMonitor(target);
        return target;
    }

    private void MoveCursorToMonitor(MonitorInfo target)
    {
        int dstX = target.X + (target.Width / 2);
        int dstY = target.Y + (target.Height / 2);

        if (_wallpaperService.Config.CursorWarpMode == CursorWarpMode.LastPosition &&
            _lastPosByDevice.TryGetValue(target.DevicePath, out var saved) &&
            ContainsPoint(target, saved.X, saved.Y))
        {
            dstX = saved.X;
            dstY = saved.Y;
        }

        var (actualX, actualY) = CursorInterop.SetPositionReliable(dstX, dstY);
        if (_wallpaperService.Config.CursorPulseEnabled)
        {
            CursorWarped?.Invoke(actualX, actualY);
        }
    }

    private static MonitorInfo? FindMonitorContaining(IReadOnlyList<MonitorInfo> monitors, int x, int y)
    {
        foreach (var m in monitors)
        {
            if (ContainsPoint(m, x, y)) return m;
        }

        return monitors
            .OrderBy(m =>
            {
                int cx = m.X + m.Width / 2;
                int cy = m.Y + m.Height / 2;
                long dx = x - cx;
                long dy = y - cy;
                return dx * dx + dy * dy;
            })
            .FirstOrDefault();
    }

    private static bool ContainsPoint(MonitorInfo m, int x, int y) =>
        x >= m.X && x < m.X + m.Width && y >= m.Y && y < m.Y + m.Height;
}
