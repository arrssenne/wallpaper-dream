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

        string? thumb = await imgSvc.GetOrCreateThumbnailAsync(newFile, 640);
        Assert.NotNull(thumb);
        Assert.True(File.Exists(thumb));
        Assert.StartsWith(paths.ThumbnailsDirectory, thumb, StringComparison.OrdinalIgnoreCase);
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

    [Fact]
    public async Task ToggleScreenLock_SkipsLockedMonitorDuringRandomAll_WhileUpdatingUnlockedMonitors()
    {
        string folder1 = Path.Combine(_tempDir, "LockF1");
        string folder2 = Path.Combine(_tempDir, "LockF2");
        string img1A = Path.Combine(folder1, "s1_a.png");
        string img1B = Path.Combine(folder1, "s1_b.png");
        string img2A = Path.Combine(folder2, "s2_a.png");
        string img2B = Path.Combine(folder2, "s2_b.png");
        await CreateImageAsync(img1A, 1920, 1080);
        await CreateImageAsync(img1B, 1920, 1080);
        await CreateImageAsync(img2A, 1920, 1080);
        await CreateImageAsync(img2B, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "lock_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var wpSvc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        wpSvc.GetProfile(1)!.Folders.Add(new WallpaperFolderConfig { Id = "f1", Name = "F1", Path = folder1 });
        wpSvc.GetProfile(2)!.Folders.Add(new WallpaperFolderConfig { Id = "f2", Name = "F2", Path = folder2 });
        wpSvc.SaveConfig();

        await wpSvc.ApplyWallpaperAsync(1, img1A);
        await wpSvc.ApplyWallpaperAsync(2, img2A);

        // Lock monitor 1
        bool locked = wpSvc.ToggleScreenLock(1);
        Assert.True(locked);
        Assert.True(wpSvc.GetMonitor(1)!.IsLocked);
        Assert.True(wpSvc.GetProfile(1)!.IsLocked);

        var res1 = await wpSvc.RandomAllAsync();
        Assert.Null(res1[1]);
        Assert.Equal(img1A, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(img2B, res1[2]);
        Assert.Equal(img2B, wpSvc.GetMonitor(2)!.CurrentWallpaperPath);

        // Manual SFW / explicit change still allowed while locked, then unlock restores RandomAll participation
        bool unlocked = wpSvc.ToggleScreenLock(1);
        Assert.False(unlocked);
        Assert.False(wpSvc.GetMonitor(1)!.IsLocked);

        var res2 = await wpSvc.RandomAllAsync();
        Assert.Equal(img1B, res2[1]);
        Assert.Equal(img1B, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
    }

    [Fact]
    public async Task NextWallpaperAsync_AdvancesForwardAfterPreviousWallpaper()
    {
        string img1 = Path.Combine(_tempDir, "nav1.png");
        string img2 = Path.Combine(_tempDir, "nav2.png");
        string img3 = Path.Combine(_tempDir, "nav3.png");
        await CreateImageAsync(img1, 1920, 1080);
        await CreateImageAsync(img2, 1920, 1080);
        await CreateImageAsync(img3, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "nav_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        await svc.ApplyWallpaperAsync(1, img1);
        await svc.ApplyWallpaperAsync(1, img2);
        await svc.ApplyWallpaperAsync(1, img3);
        Assert.Equal(img3, svc.GetMonitor(1)!.CurrentWallpaperPath);

        string? prev1 = await svc.PreviousWallpaperAsync(1);
        Assert.Equal(img2, prev1);
        Assert.Equal(img2, svc.GetMonitor(1)!.CurrentWallpaperPath);

        string? prev2 = await svc.PreviousWallpaperAsync(1);
        Assert.Equal(img1, prev2);
        Assert.Equal(img1, svc.GetMonitor(1)!.CurrentWallpaperPath);

        string? next1 = await svc.NextWallpaperAsync(1);
        Assert.Equal(img2, next1);
        Assert.Equal(img2, svc.GetMonitor(1)!.CurrentWallpaperPath);

        string? next2 = await svc.NextWallpaperAsync(1);
        Assert.Equal(img3, next2);
        Assert.Equal(img3, svc.GetMonitor(1)!.CurrentWallpaperPath);
    }

    [Fact]
    public async Task ResolveFolders_SupportsFolderCAndBeyond()
    {
        string folderA = Path.Combine(_tempDir, "FolderA");
        string folderB = Path.Combine(_tempDir, "FolderB");
        string folderC = Path.Combine(_tempDir, "FolderC");
        string imgA = Path.Combine(folderA, "a1.png");
        string imgB = Path.Combine(folderB, "b1.png");
        string imgC = Path.Combine(folderC, "c1.png");
        await CreateImageAsync(imgA, 1920, 1080);
        await CreateImageAsync(imgB, 1920, 1080);
        await CreateImageAsync(imgC, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "folders_c_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        var prof1 = svc.GetProfile(1)!;
        prof1.Folders.Add(new WallpaperFolderConfig { Id = "fA", Name = "A", Path = folderA });
        prof1.Folders.Add(new WallpaperFolderConfig { Id = "fB", Name = "B", Path = folderB });
        prof1.Folders.Add(new WallpaperFolderConfig { Id = "fC", Name = "C", Path = folderC });
        svc.SaveConfig();

        var imgsC = svc.GetScreenImages(1, "C");
        Assert.Single(imgsC);

        string? picked = await svc.RandomScreenAsync(1, "C");
        Assert.Equal(imgC, picked);
        Assert.Equal(imgC, svc.GetMonitor(1)!.CurrentWallpaperPath);
    }

    [Fact]
    public async Task Scenes_SaveApplyRenameAndDelete_WorksEndToEnd()
    {
        string wp1A = Path.Combine(_tempDir, "scene_1a.png");
        string wp2A = Path.Combine(_tempDir, "scene_2a.png");
        string wp1B = Path.Combine(_tempDir, "scene_1b.png");
        string wp2B = Path.Combine(_tempDir, "scene_2b.png");
        await CreateImageAsync(wp1A, 1920, 1080);
        await CreateImageAsync(wp2A, 1920, 1080);
        await CreateImageAsync(wp1B, 1920, 1080);
        await CreateImageAsync(wp2B, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "scenes_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        await svc.ApplyWallpaperAsync(1, wp1A);
        await svc.ApplyWallpaperAsync(2, wp2A);

        var scene = svc.SaveCurrentAsScene("Work");
        Assert.NotNull(scene);
        Assert.Equal("Work", scene.Name);

        await svc.ApplyWallpaperAsync(1, wp1B);
        await svc.ApplyWallpaperAsync(2, wp2B);
        Assert.Equal(wp1B, svc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(wp2B, svc.GetMonitor(2)!.CurrentWallpaperPath);

        await svc.ApplySceneAsync("Work");
        Assert.Equal(wp1A, svc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(wp2A, svc.GetMonitor(2)!.CurrentWallpaperPath);

        svc.RenameScene(scene.Id, "Studio");
        Assert.Equal("Studio", scene.Name);

        svc.DeleteScene(scene.Id);
        Assert.DoesNotContain(svc.Config.Scenes, s => s.Id == scene.Id);
    }

    [Fact]
    public async Task RenameScene_ReturnsFalseOnDuplicateName()
    {
        string wp1 = Path.Combine(_tempDir, "dup_scene1.png");
        string wp2 = Path.Combine(_tempDir, "dup_scene2.png");
        await CreateImageAsync(wp1, 1920, 1080);
        await CreateImageAsync(wp2, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "dup_scene_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        await svc.ApplyWallpaperAsync(1, wp1);
        var scene1 = svc.SaveCurrentAsScene("Work");
        await svc.ApplyWallpaperAsync(1, wp2);
        var scene2 = svc.SaveCurrentAsScene("Play");

        Assert.False(svc.RenameScene(scene2.Id, "Work"));
        Assert.False(svc.RenameScene(scene2.Id, "work"));
        Assert.Equal("Play", scene2.Name);
        Assert.True(svc.RenameScene(scene2.Id, "Gaming"));
        Assert.Equal("Gaming", scene2.Name);
        Assert.Equal("Work", scene1.Name);
    }

    [Fact]
    public async Task FavoritesAndBlacklist_ManageImagesAndFilterScreenPools()
    {
        string folder = Path.Combine(_tempDir, "FavBlack");
        string img1 = Path.Combine(folder, "img1.png");
        string img2 = Path.Combine(folder, "img2.png");
        string bad = Path.Combine(folder, "bad.png");
        await CreateImageAsync(img1, 1920, 1080);
        await CreateImageAsync(img2, 1920, 1080);
        await CreateImageAsync(bad, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "fav_black_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        svc.GetProfile(1)!.Folders.Add(new WallpaperFolderConfig { Id = "f1", Name = "Main", Path = folder });
        svc.SaveConfig();

        Assert.True(svc.ToggleFavorite(img1));
        Assert.True(svc.IsFavorite(img1));
        Assert.Single(svc.GetFavoriteImages());
        Assert.Equal([img1], svc.GetScreenImages(1, "FAVORITES").Select(e => e.FilePath).ToArray());

        Assert.False(svc.ToggleFavorite(img1));
        Assert.False(svc.IsFavorite(img1));
        Assert.Empty(svc.GetFavoriteImages());

        svc.AddToBlacklist(bad);
        Assert.True(svc.IsBlacklisted(bad));
        var pool = svc.GetScreenImages(1, "A").Select(e => e.FilePath).ToList();
        Assert.DoesNotContain(bad, pool);
        Assert.Equal(2, pool.Count);

        svc.ClearBlacklist();
        Assert.False(svc.IsBlacklisted(bad));
        Assert.Equal(3, svc.GetScreenImages(1, "A").Count);
    }

    [Fact]
    public async Task ApplyWallpaperToAllUnlocked_CopyFoldersToScreen_AndApplyPanoramicWallpaper_WorkCorrectly()
    {
        string folderA = Path.Combine(_tempDir, "CopyA");
        string folderB = Path.Combine(_tempDir, "CopyB");
        string wpA = Path.Combine(folderA, "a.png");
        string wpB = Path.Combine(folderB, "b.png");
        string shared = Path.Combine(_tempDir, "shared.png");
        string pano = Path.Combine(_tempDir, "pano_wide.png");
        await CreateImageAsync(wpA, 1920, 1080);
        await CreateImageAsync(wpB, 1920, 1080);
        await CreateImageAsync(shared, 1920, 1080);
        await CreateImageAsync(pano, 3840, 2160);

        var paths = new AppPaths(Path.Combine(_tempDir, "multi_ops_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        var p1 = svc.GetProfile(1)!;
        p1.Folders.Add(new WallpaperFolderConfig { Id = "fA", Name = "Jour", Path = folderA });
        p1.Folders.Add(new WallpaperFolderConfig { Id = "fB", Name = "Nuit", Path = folderB });
        p1.ActiveFolderId = "fB";
        svc.SaveConfig();

        svc.CopyFoldersToScreen(1, 2);
        var p2 = svc.GetProfile(2)!;
        Assert.Equal(2, p2.Folders.Count);
        Assert.Equal(["Jour", "Nuit"], p2.Folders.Select(f => f.Name).ToArray());
        Assert.Equal([folderA, folderB], p2.Folders.Select(f => f.Path).ToArray());

        await svc.ApplyWallpaperAsync(2, wpB);
        svc.ToggleScreenLock(2);

        await svc.ApplyWallpaperToAllUnlockedAsync(shared);
        Assert.Equal(shared, svc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Equal(wpB, svc.GetMonitor(2)!.CurrentWallpaperPath);
        Assert.Equal(shared, svc.GetMonitor(3)!.CurrentWallpaperPath);

        svc.ToggleScreenLock(2);
        await svc.ApplyPanoramicWallpaperAsync(pano);
        Assert.NotNull(svc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.NotNull(svc.GetMonitor(2)!.CurrentWallpaperPath);
        Assert.NotNull(svc.GetMonitor(3)!.CurrentWallpaperPath);
        Assert.NotEqual(shared, svc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.NotEqual(wpB, svc.GetMonitor(2)!.CurrentWallpaperPath);
    }

    [Fact]
    public async Task ApplySafeModeScreenAsync_PreserveSafeModeTrue_KeepsSafeModeActive()
    {
        string orig1 = Path.Combine(_tempDir, "sm_orig1.png");
        string orig2 = Path.Combine(_tempDir, "sm_orig2.png");
        string sfw1 = Path.Combine(_tempDir, "sm_sfw1.png");
        string sfw2 = Path.Combine(_tempDir, "sm_sfw2.png");
        await CreateImageAsync(orig1, 1920, 1080);
        await CreateImageAsync(orig2, 1920, 1080);
        await CreateImageAsync(sfw1, 1920, 1080);
        await CreateImageAsync(sfw2, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "sm_preserve_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        await svc.ApplyWallpaperAsync(1, orig1);
        await svc.ApplyWallpaperAsync(2, orig2);
        svc.GetProfile(1)!.SafeWallpaperPath = sfw1;
        svc.GetProfile(2)!.SafeWallpaperPath = sfw2;
        svc.SaveConfig();

        await svc.ToggleSafeModeAsync();
        Assert.True(svc.IsSafeModeActive);

        await svc.ApplySafeModeScreenAsync(2);
        Assert.True(svc.IsSafeModeActive);
        Assert.Equal(sfw2, svc.GetMonitor(2)!.CurrentWallpaperPath);

        // Applying a regular wallpaper with preserveSafeMode: false exits safe mode
        await svc.ApplyWallpaperAsync(1, orig1, preserveSafeMode: false);
        Assert.False(svc.IsSafeModeActive);
    }

    [Fact]
    public async Task RandomScreenAsync_RespectsOrientationFilterEvenAfterRecentPortraitDrawsExhaustPool()
    {
        string folder = Path.Combine(_tempDir, "MixedSmall");
        string p1 = Path.Combine(folder, "portrait_1.png");
        string p2 = Path.Combine(folder, "portrait_2.png");
        string l1 = Path.Combine(folder, "landscape_1.png");
        string l2 = Path.Combine(folder, "landscape_2.png");
        await CreateImageAsync(p1, 1080, 1920);
        await CreateImageAsync(p2, 1080, 1920);
        await CreateImageAsync(l1, 1920, 1080);
        await CreateImageAsync(l2, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "orient_exhaust_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        var portraitMon = svc.Monitors.First(m => m.Orientation == OrientationKind.Portrait);
        var prof = svc.GetProfile(portraitMon.Index)!;
        prof.Folders.Add(new WallpaperFolderConfig { Id = "fMix", Name = "Mix", Path = folder });
        prof.ActiveFolderId = "fMix";
        prof.OrientationFilter = OrientationFilter.MatchMonitor;
        svc.SaveConfig();

        for (int i = 0; i < 6; i++)
        {
            string? picked = await svc.RandomScreenAsync(portraitMon.Index, "A");
            Assert.NotNull(picked);
            Assert.True(picked == p1 || picked == p2,
                $"Draw {i + 1} violated OrientationFilter by picking non-portrait image: {picked}");
        }
    }

    [Fact]
    public async Task ScheduleRules_AddUpdateRunNowAndDelete_WorksEndToEnd()
    {
        string folder = Path.Combine(_tempDir, "SchedFolder");
        string wp = Path.Combine(folder, "sched1.png");
        await CreateImageAsync(wp, 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "sched_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);

        svc.GetProfile(1)!.Folders.Add(new WallpaperFolderConfig { Id = "f1", Name = "Sched", Path = folder });
        svc.SaveConfig();

        await svc.ApplyWallpaperAsync(1, wp);
        var scene = svc.SaveCurrentAsScene("MorningScene");

        string altWp = Path.Combine(_tempDir, "alt_wp.png");
        await CreateImageAsync(altWp, 1920, 1080);
        await svc.ApplyWallpaperAsync(1, altWp);
        Assert.Equal(altWp, svc.GetMonitor(1)!.CurrentWallpaperPath);

        var rule = new ScheduleRule
        {
            Id = "rule-1",
            Name = "Morning",
            Enabled = true,
            ActionKind = ScheduleActionKind.ApplyScene,
            TargetFolderOrScene = scene.Name
        };
        svc.AddOrUpdateScheduleRule(rule);
        Assert.Contains(svc.Config.ScheduleRules, r => r.Id == "rule-1" && r.Name == "Morning");

        rule.Name = "Morning Updated";
        svc.AddOrUpdateScheduleRule(rule);
        Assert.Single(svc.Config.ScheduleRules, r => r.Id == "rule-1");
        Assert.Equal("Morning Updated", svc.Config.ScheduleRules.First(r => r.Id == "rule-1").Name);

        await svc.RunScheduleRuleNowAsync("rule-1");
        Assert.Equal(wp, svc.GetMonitor(1)!.CurrentWallpaperPath);

        Assert.True(svc.DeleteScheduleRule("rule-1"));
        Assert.False(svc.DeleteScheduleRule("rule-1"));
        Assert.DoesNotContain(svc.Config.ScheduleRules, r => r.Id == "rule-1");
    }

    [Fact]
    public async Task FullscreenDetector_ExposesIsAutoPausedByFullscreen()
    {
        string folder = Path.Combine(_tempDir, "FsFolder");
        await CreateImageAsync(Path.Combine(folder, "fs1.png"), 1920, 1080);
        await CreateImageAsync(Path.Combine(folder, "fs2.png"), 1920, 1080);

        var paths = new AppPaths(Path.Combine(_tempDir, "fs_data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();

        bool fullscreen = true;
        using var svc = new WallpaperService(backend, cfgSvc, imgSvc, watcher, fullscreenDetector: () => fullscreen);
        Assert.False(svc.IsAutoPausedByFullscreen);

        svc.GetProfile(1)!.Folders.Add(new WallpaperFolderConfig { Id = "f1", Name = "FS", Path = folder });
        svc.Config.PauseTimerOnFullscreen = true;
        svc.Config.GlobalAutoRotateEnabled = true;
        svc.Config.GlobalAutoRotateMinutes = 1;
        svc.SaveConfig();

        var tickMethod = typeof(WallpaperService).GetMethod(
            "OnRotationTickAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(tickMethod);

        await (Task)tickMethod.Invoke(svc, null)!;
        Assert.True(svc.IsAutoPausedByFullscreen);

        fullscreen = false;
        await (Task)tickMethod.Invoke(svc, null)!;
        Assert.False(svc.IsAutoPausedByFullscreen);
    }
}
