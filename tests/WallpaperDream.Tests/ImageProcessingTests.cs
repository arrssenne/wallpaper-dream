using System.Security.Cryptography;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Services;
using Xunit;

namespace WallpaperDream.Tests;

public sealed class ImageProcessingTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WD_ImgTest_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public async Task WebpAndPortraitPreRender_NeverModifiesOriginalAndMatchesExactMonitorDimensions()
    {
        Directory.CreateDirectory(_tempDir);
        string dataDir = Path.Combine(_tempDir, "data");
        var paths = new AppPaths(dataDir);
        var imgSvc = new ImageProcessingService(paths);

        string webpPath = Path.Combine(_tempDir, "sample.webp");
        using (var img = new Image<Rgba32>(1600, 900, new Rgba32(139, 92, 246)))
        {
            await img.SaveAsWebpAsync(webpPath);
        }
        byte[] hashBefore = SHA256.HashData(await File.ReadAllBytesAsync(webpPath));

        string? thumb = await imgSvc.GetOrCreateThumbnailAsync(webpPath, 240);
        Assert.NotNull(thumb);
        Assert.True(File.Exists(thumb));

        var portraitMon = new MonitorInfo
        {
            Index = 2,
            DevicePath = "M2",
            Width = 1080,
            Height = 1920
        };

        foreach (FitMode mode in Enum.GetValues<FitMode>())
        {
            string rendered = await imgSvc.PrepareWallpaperForMonitorAsync(webpPath, portraitMon, mode, "#0D0B14");
            Assert.True(File.Exists(rendered));
            Assert.EndsWith(".jpg", rendered, StringComparison.OrdinalIgnoreCase);

            var dims = ImageProcessingService.TryIdentifyDimensions(rendered);
            Assert.NotNull(dims);
            Assert.Equal((1080, 1920), dims.Value);
        }

        byte[] hashAfter = SHA256.HashData(await File.ReadAllBytesAsync(webpPath));
        Assert.Equal(hashBefore, hashAfter);
    }

    [Fact]
    public async Task NativeJpgWithFillAndNoPreRenderForce_ReturnsOriginalDirectly()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "data"));
        var imgSvc = new ImageProcessingService(paths);

        string jpgPath = Path.Combine(_tempDir, "native.jpg");
        using (var img = new Image<Rgba32>(800, 600, new Rgba32(16, 185, 129)))
        {
            await img.SaveAsJpegAsync(jpgPath);
        }

        var mon = new MonitorInfo { Index = 1, DevicePath = "M1", Width = 2560, Height = 1440 };
        string result = await imgSvc.PrepareWallpaperForMonitorAsync(jpgPath, mon, FitMode.Fill, "#0D0B14", forcePreRender: false);
        Assert.Equal(jpgPath, result);
    }

    [Fact]
    public async Task FitModeWithAmbientBlurFill_FillsLetterboxBarsInsteadOfSolidBackground()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "blur_data"));
        var imgSvc = new ImageProcessingService(paths);

        string srcPath = Path.Combine(_tempDir, "wide_emerald.png");
        using (var img = new Image<Rgba32>(1600, 900, new Rgba32(16, 185, 129)))
        {
            await img.SaveAsPngAsync(srcPath);
        }

        var portraitMon = new MonitorInfo { Index = 3, DevicePath = "M3", Width = 1080, Height = 1920 };
        string solidRendered = await imgSvc.PrepareWallpaperForMonitorAsync(srcPath, portraitMon, FitMode.Fit, "#0D0B14", forcePreRender: true, ambientBlurFill: false);
        string blurRendered = await imgSvc.PrepareWallpaperForMonitorAsync(srcPath, portraitMon, FitMode.Fit, "#0D0B14", forcePreRender: true, ambientBlurFill: true);

        Assert.NotEqual(solidRendered, blurRendered);

        using var solidImg = await Image.LoadAsync<Rgba32>(solidRendered);
        using var blurImg = await Image.LoadAsync<Rgba32>(blurRendered);

        // Top border pixel (0, 20): solid should be near #0D0B14 (dark), blur should have noticeable green channel from the blurred emerald image
        var solidTop = solidImg[540, 20];
        var blurTop = blurImg[540, 20];
        Assert.True(blurTop.G > solidTop.G + 30, $"Expected blurred bar green > solid green, got blur={blurTop.G} solid={solidTop.G}");
    }

    [Fact]
    public async Task FitModeWithCustomBackgroundHex_RendersCustomBandColor()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "bg_color_data"));
        var imgSvc = new ImageProcessingService(paths);

        string srcPath = Path.Combine(_tempDir, "wide_green_band.png");
        using (var img = new Image<Rgba32>(1600, 900, new Rgba32(16, 185, 129)))
        {
            await img.SaveAsPngAsync(srcPath);
        }

        var portraitMon = new MonitorInfo { Index = 3, DevicePath = "M3", Width = 1080, Height = 1920 };
        string defaultRendered = await imgSvc.PrepareWallpaperForMonitorAsync(srcPath, portraitMon, FitMode.Fit, "#0D0B14", forcePreRender: true, ambientBlurFill: false);
        string violetRendered = await imgSvc.PrepareWallpaperForMonitorAsync(srcPath, portraitMon, FitMode.Fit, "#7C3AED", forcePreRender: true, ambientBlurFill: false);

        Assert.NotEqual(defaultRendered, violetRendered);

        using var defaultImg = await Image.LoadAsync<Rgba32>(defaultRendered);
        using var violetImg = await Image.LoadAsync<Rgba32>(violetRendered);

        var defaultTop = defaultImg[10, 10];
        var violetTop = violetImg[10, 10];
        Assert.True(violetTop.R > 95 && violetTop.B > 180 && violetTop.G < 90,
            $"Expected violet band pixel near #7C3AED, got R={violetTop.R}, G={violetTop.G}, B={violetTop.B}");
        Assert.True(violetTop.B > defaultTop.B + 120,
            $"Expected custom band blue channel > default, got violet={violetTop.B}, default={defaultTop.B}");
    }

    [Fact]
    public async Task FitAndCenterModes_TrimBakedInBlackLetterboxBars_AndReplaceWithBlurOrCustomColor()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "baked_bars_data"));
        var imgSvc = new ImageProcessingService(paths);

        string srcPath = Path.Combine(_tempDir, "baked_sport_like.png");
        using (var img = new Image<Rgba32>(2560, 1440, new Rgba32(0, 0, 0)))
        {
            img.ProcessPixelRows(accessor =>
            {
                var emerald = new Rgba32(16, 185, 129);
                for (int y = 308; y < 1440 - 309; y++)
                {
                    accessor.GetRowSpan(y).Fill(emerald);
                }
            });
            await img.SaveAsPngAsync(srcPath);
        }

        byte[] hashBefore = SHA256.HashData(await File.ReadAllBytesAsync(srcPath));
        var mon = new MonitorInfo { Index = 1, DevicePath = "M1", Width = 2560, Height = 1440 };

        string customRendered = await imgSvc.PrepareWallpaperForMonitorAsync(
            srcPath, mon, FitMode.Center, "#3F0044", forcePreRender: true, ambientBlurFill: false);
        string blurRendered = await imgSvc.PrepareWallpaperForMonitorAsync(
            srcPath, mon, FitMode.Center, "#0D0B14", forcePreRender: true, ambientBlurFill: true);

        using (var customImg = await Image.LoadAsync<Rgba32>(customRendered))
        {
            var topBand = customImg[100, 50];
            var center = customImg[1280, 720];
            Assert.True(topBand.R > 45 && topBand.B > 50 && topBand.G < 20,
                $"Expected custom band #3F0044 in trimmed area, got R={topBand.R}, G={topBand.G}, B={topBand.B}");
            Assert.True(center.G > 150, $"Expected emerald center preserved, got G={center.G}");
        }

        using (var blurImg = await Image.LoadAsync<Rgba32>(blurRendered))
        {
            var topBand = blurImg[100, 50];
            Assert.True(topBand.G > 60,
                $"Expected ambient blur green channel > 60 in trimmed area, got R={topBand.R}, G={topBand.G}, B={topBand.B}");
        }

        byte[] hashAfter = SHA256.HashData(await File.ReadAllBytesAsync(srcPath));
        Assert.Equal(hashBefore, hashAfter);
    }

    [Fact]
    public async Task FillModeWithAmbientBlurAndBakedInBlackBars_TrimsBarsAndAppliesAmbientBlur()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "fill_blur_data"));
        var imgSvc = new ImageProcessingService(paths);

        string srcPath = Path.Combine(_tempDir, "baked_birthday_like.png");
        using (var img = new Image<Rgba32>(2560, 1440, new Rgba32(0, 0, 0)))
        {
            img.ProcessPixelRows(accessor =>
            {
                var emerald = new Rgba32(16, 185, 129);
                for (int y = 304; y < 1440 - 313; y++)
                {
                    accessor.GetRowSpan(y).Fill(emerald);
                }
            });
            await img.SaveAsPngAsync(srcPath);
        }

        var mon2 = new MonitorInfo { Index = 2, DevicePath = "M2", Width = 1920, Height = 1080 };
        string rendered = await imgSvc.PrepareWallpaperForMonitorAsync(
            srcPath, mon2, FitMode.Fill, "#0D0B14", forcePreRender: false, ambientBlurFill: true);

        Assert.NotEqual(srcPath, rendered);
        Assert.Equal((1920, 1080), ImageProcessingService.TryIdentifyDimensions(rendered));

        using var outImg = await Image.LoadAsync<Rgba32>(rendered);
        var topBand = outImg[100, 30];
        var center = outImg[960, 540];
        Assert.True(topBand.G > 80,
            $"Expected bright ambient blur green > 80 in trimmed Fill band, got R={topBand.R}, G={topBand.G}, B={topBand.B}");
        Assert.True(center.G > 150, $"Expected emerald center preserved, got G={center.G}");
    }

    [Fact]
    public async Task PrepareWallpaperForMonitorAsync_ConcurrentSameResolutionMonitors_DoesNotCollideOnTempFiles()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "concurrent_data"));
        var imgSvc = new ImageProcessingService(paths);

        string srcPath = Path.Combine(_tempDir, "concurrent_src.png");
        using (var img = new Image<Rgba32>(1600, 900, new Rgba32(139, 92, 246)))
        {
            await img.SaveAsPngAsync(srcPath);
        }

        var mon1 = new MonitorInfo { Index = 1, DevicePath = "M1", Width = 1080, Height = 1920 };
        var mon2 = new MonitorInfo { Index = 2, DevicePath = "M2", Width = 1080, Height = 1920 };

        string[] results = await Task.WhenAll(
            imgSvc.PrepareWallpaperForMonitorAsync(srcPath, mon1, FitMode.Fit, "#0D0B14", forcePreRender: true, ambientBlurFill: true),
            imgSvc.PrepareWallpaperForMonitorAsync(srcPath, mon2, FitMode.Fit, "#0D0B14", forcePreRender: true, ambientBlurFill: true));

        Assert.Equal(2, results.Length);
        Assert.Equal(results[0], results[1]);
        Assert.True(File.Exists(results[0]));
        Assert.Equal((1080, 1920), ImageProcessingService.TryIdentifyDimensions(results[0]));
    }

    [Fact]
    public async Task TryIdentifyDimensionsCached_ReturnsDimensionsAndInvalidatesOnChange()
    {
        Directory.CreateDirectory(_tempDir);
        string srcPath = Path.Combine(_tempDir, "dims_cached.png");
        using (var img = new Image<Rgba32>(800, 600, new Rgba32(16, 185, 129)))
        {
            await img.SaveAsPngAsync(srcPath);
        }

        var fi = new FileInfo(srcPath);
        var first = ImageProcessingService.TryIdentifyDimensionsCached(srcPath, fi.LastWriteTimeUtc.Ticks, fi.Length);
        Assert.Equal((800, 600), first);

        var second = ImageProcessingService.TryIdentifyDimensionsCached(srcPath, fi.LastWriteTimeUtc.Ticks, fi.Length);
        Assert.Equal((800, 600), second);

        using (var img2 = new Image<Rgba32>(1200, 900, new Rgba32(139, 92, 246)))
        {
            await img2.SaveAsPngAsync(srcPath);
        }

        fi.Refresh();
        var updated = ImageProcessingService.TryIdentifyDimensionsCached(srcPath, fi.LastWriteTimeUtc.Ticks + 1, fi.Length);
        Assert.Equal((1200, 900), updated);
    }

    [Fact]
    public void CleanupOldRenderedFiles_SkipsProtectedPaths()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "cleanup_data"));
        var imgSvc = new ImageProcessingService(paths);

        var files = new List<string>();
        DateTime baseTime = DateTime.UtcNow.AddMinutes(-10);
        for (int i = 0; i < 5; i++)
        {
            string f = Path.Combine(paths.RenderedDirectory, $"render_{i}.jpg");
            File.WriteAllBytes(f, [1, 2, 3, (byte)i]);
            File.SetLastWriteTimeUtc(f, baseTime.AddMinutes(i));
            files.Add(f);
        }

        // Protect the two oldest files (index 0 and 1); keep maxKeep=2 unprotected
        imgSvc.CleanupOldRenderedFiles(2, [files[0], files[1]]);

        Assert.True(File.Exists(files[0]));
        Assert.True(File.Exists(files[1]));
        Assert.False(File.Exists(files[2]));
        Assert.True(File.Exists(files[3]));
        Assert.True(File.Exists(files[4]));
    }

    [Fact]
    public async Task PreparePanoramicSlicesAsync_MixedLandscapePortraitAndNegativeCoords_OutputsExactMonitorDimensions()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "pano_data"));
        var imgSvc = new ImageProcessingService(paths);

        string srcPath = Path.Combine(_tempDir, "panoramic.png");
        using (var img = new Image<Rgba32>(3840, 2160, new Rgba32(139, 92, 246)))
        {
            await img.SaveAsPngAsync(srcPath);
        }

        var targets = new List<MonitorInfo>
        {
            new() { Index = 1, DevicePath = "M1", X = 0, Y = 0, Width = 2560, Height = 1440, IsPrimary = true },
            new() { Index = 2, DevicePath = "M2", X = 2560, Y = 0, Width = 1080, Height = 1920 },
            new() { Index = 3, DevicePath = "M3", X = -1873, Y = 1440, Width = 1920, Height = 1080 }
        };

        var slices = await imgSvc.PreparePanoramicSlicesAsync(srcPath, targets);

        Assert.Equal(3, slices.Count);
        foreach (var mon in targets)
        {
            Assert.True(slices.TryGetValue(mon.Index, out string? slicePath));
            Assert.False(string.IsNullOrWhiteSpace(slicePath));
            Assert.True(File.Exists(slicePath));
            Assert.Equal((mon.Width, mon.Height), ImageProcessingService.TryIdentifyDimensions(slicePath));
        }
    }
}
