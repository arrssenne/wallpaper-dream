using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Services;
using Xunit;

namespace WallpaperDream.Tests;

public sealed class WallpaperAndWatcherTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WD_WpTest_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    private static async Task CreateImageAsync(string path, int w, int h)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var img = new Image<Rgba32>(w, h, new Rgba32(16, 185, 129));
        if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            await img.SaveAsWebpAsync(path);
        else
            await img.SaveAsPngAsync(path);
    }

    [Fact]
    public async Task WallpaperService_SupportsMultipleFolders_AntiRepeat_Previous_AndOrientationFilter()
    {
        string folderA = Path.Combine(_tempDir, "Jour");
        string folderB = Path.Combine(_tempDir, "Nuit");
        string folderC = Path.Combine(_tempDir, "Favoris");
        string subDir = Path.Combine(folderA, "Sub");

        await CreateImageAsync(Path.Combine(folderA, "day1.png"), 1920, 1080);
        await CreateImageAsync(Path.Combine(subDir, "day2_sub.webp"), 1920, 1080);
        await CreateImageAsync(Path.Combine(folderB, "night1.png"), 1920, 1080);
        await CreateImageAsync(Path.Combine(folderB, "night2.png"), 1920, 1080);
        await CreateImageAsync(Path.Combine(folderC, "portrait1.png"), 1080, 1920);
        await CreateImageAsync(Path.Combine(folderC, "landscape1.png"), 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        Assert.Equal(3, svc.Monitors.Count);
        var prof1 = svc.GetProfile(1)!;
        prof1.Folders.Add(new WallpaperFolderConfig { Id = "fA", Name = "Jour", Path = folderA, IncludeSubdirectories = true });
        prof1.Folders.Add(new WallpaperFolderConfig { Id = "fB", Name = "Nuit", Path = folderB });
        prof1.Folders.Add(new WallpaperFolderConfig { Id = "fC", Name = "Favoris", Path = folderC });
        prof1.ActiveFolderId = "fA";
        svc.SaveConfig();

        var imgsA = svc.GetScreenImages(1, "A");
        Assert.Equal(2, imgsA.Count);

        string? first = await svc.RandomScreenAsync(1, "B");
        string? second = await svc.RandomScreenAsync(1, "B");
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);

        string? prev = await svc.PreviousWallpaperAsync(1);
        Assert.Equal(first, prev);

        // Orientation filter on Portrait screen
        var portraitMon = svc.Monitors.First(m => m.Orientation == OrientationKind.Portrait);
        var profPortrait = svc.GetProfile(portraitMon.Index)!;
        profPortrait.Folders.Add(new WallpaperFolderConfig { Id = "fMix", Name = "Favoris", Path = folderC });
        profPortrait.ActiveFolderId = "fMix";
        profPortrait.OrientationFilter = OrientationFilter.MatchMonitor;
        svc.SaveConfig();

        string? chosenPortrait = await svc.RandomScreenAsync(portraitMon.Index, "Favoris");
        Assert.NotNull(chosenPortrait);
        Assert.EndsWith("portrait1.png", chosenPortrait, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FolderWatcher_DetectsNewImageAndCachesThumbnail()
    {
        string watchDir = Path.Combine(_tempDir, "Watched");
        Directory.CreateDirectory(watchDir);

        var paths = new AppPaths(Path.Combine(_tempDir, "data"));
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);

        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.FolderImagesChanged += folder => tcs.TrySetResult(folder);
        watcher.UpdateWatchedFolders([new WallpaperFolderConfig { Name = "Watch", Path = watchDir }]);

        string newFile = Path.Combine(watchDir, "fresh.webp");
        await CreateImageAsync(newFile, 640, 480);

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(5000));
        Assert.Equal(tcs.Task, completed);

        string? thumb = await imgSvc.GetOrCreateThumbnailAsync(newFile, 320);
        Assert.NotNull(thumb);
        Assert.True(File.Exists(thumb));
    }

    [Fact]
    public void CursorWarpService_DefaultCycle_RotatesScreen1To2To3AndReverse()
    {
        var paths = new AppPaths(Path.Combine(_tempDir, "cursor_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var wpSvc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);
        var cursorSvc = new CursorWarpService(wpSvc);

        var order = cursorSvc.GetCycleOrder();
        Assert.Equal([1, 2, 3], order.Select(m => m.Index).ToArray());

        var m1 = wpSvc.GetMonitor(1)!;
        var m2 = wpSvc.GetMonitor(2)!;
        var m3 = wpSvc.GetMonitor(3)!;

        Assert.Equal(2, cursorSvc.ComputeNextMonitor(m1)!.Index);
        Assert.Equal(3, cursorSvc.ComputeNextMonitor(m2)!.Index);
        Assert.Equal(1, cursorSvc.ComputeNextMonitor(m3)!.Index);

        Assert.Equal(3, cursorSvc.ComputePreviousMonitor(m1)!.Index);
        Assert.Equal(1, cursorSvc.ComputePreviousMonitor(m2)!.Index);
        Assert.Equal(2, cursorSvc.ComputePreviousMonitor(m3)!.Index);
    }

    [Fact]
    public async Task ApplySafeModeAsync_AppliesConfiguredBaseImagePerMonitorAndPausesTimer()
    {
        string sfw1 = Path.Combine(_tempDir, "sfw1.png");
        string sfw2 = Path.Combine(_tempDir, "sfw2.png");
        string sfw3 = Path.Combine(_tempDir, "sfw3.png");
        await CreateImageAsync(sfw1, 1920, 1080);
        await CreateImageAsync(sfw2, 1920, 1080);
        await CreateImageAsync(sfw3, 1080, 1920);

        var paths = new AppPaths(Path.Combine(_tempDir, "sfw_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var wpSvc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        wpSvc.GetProfile(1)!.SafeWallpaperPath = sfw1;
        wpSvc.GetProfile(2)!.SafeWallpaperPath = sfw2;
        wpSvc.GetProfile(3)!.SafeWallpaperPath = sfw3;
        wpSvc.Config.SafeModePausesTimer = true;
        wpSvc.SaveConfig();

        var applied = await wpSvc.ApplySafeModeAsync();
        Assert.Equal(sfw1, applied[1]);
        Assert.Equal(sfw2, applied[2]);
        Assert.Equal(sfw3, applied[3]);
        Assert.Equal(sfw1, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(sfw2, wpSvc.GetMonitor(2)!.CurrentWallpaperPath);
        Assert.Equal(sfw3, wpSvc.GetMonitor(3)!.CurrentWallpaperPath);
        Assert.True(wpSvc.IsTimerPaused);
    }

    [Fact]
    public async Task ApplySafeModeScreenAsync_AppliesOnlyTargetScreenWithoutChangingOthers()
    {
        string img1 = Path.Combine(_tempDir, "m1.png");
        string sfw2 = Path.Combine(_tempDir, "sfw2_only.png");
        await CreateImageAsync(img1, 1920, 1080);
        await CreateImageAsync(sfw2, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "sfw_single_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var wpSvc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        await wpSvc.ApplyWallpaperAsync(1, img1);
        wpSvc.GetProfile(2)!.SafeWallpaperPath = sfw2;
        wpSvc.SaveConfig();

        string? applied = await wpSvc.ApplySafeModeScreenAsync(2);
        Assert.Equal(sfw2, applied);
        Assert.Equal(img1, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(sfw2, wpSvc.GetMonitor(2)!.CurrentWallpaperPath);
        Assert.Null(wpSvc.GetMonitor(3)!.CurrentWallpaperPath);
    }

    [Fact]
    public async Task ToggleSafeModeAsync_EntersSafeModeThenRestoresPreviousWallpapersAndTimer()
    {
        string orig1 = Path.Combine(_tempDir, "orig1.png");
        string orig2 = Path.Combine(_tempDir, "orig2.png");
        string sfw1 = Path.Combine(_tempDir, "t_sfw1.png");
        string sfw2 = Path.Combine(_tempDir, "t_sfw2.png");
        await CreateImageAsync(orig1, 1920, 1080);
        await CreateImageAsync(orig2, 1920, 1080);
        await CreateImageAsync(sfw1, 1920, 1080);
        await CreateImageAsync(sfw2, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "sfw_toggle_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var wpSvc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        await wpSvc.ApplyWallpaperAsync(1, orig1);
        await wpSvc.ApplyWallpaperAsync(2, orig2);

        wpSvc.GetProfile(1)!.SafeWallpaperPath = sfw1;
        wpSvc.GetProfile(2)!.SafeWallpaperPath = sfw2;
        wpSvc.Config.SafeModePausesTimer = true;
        wpSvc.SaveConfig();

        Assert.False(wpSvc.IsSafeModeActive);
        Assert.False(wpSvc.IsTimerPaused);

        // 1er appui : entre en Mode SFW et met en pause la minuterie
        await wpSvc.ToggleSafeModeAsync();
        Assert.True(wpSvc.IsSafeModeActive);
        Assert.True(wpSvc.IsTimerPaused);
        Assert.Equal(sfw1, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(sfw2, wpSvc.GetMonitor(2)!.CurrentWallpaperPath);

        // 2e appui : restaure les fonds d'écran précédents et reprend la minuterie
        await wpSvc.ToggleSafeModeAsync();
        Assert.False(wpSvc.IsSafeModeActive);
        Assert.False(wpSvc.IsTimerPaused);
        Assert.Equal(orig1, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(orig2, wpSvc.GetMonitor(2)!.CurrentWallpaperPath);
    }
}
