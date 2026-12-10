using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using WallpaperDream.Core.Models;

namespace WallpaperDream.Core.Services;

public sealed class ImageProcessingService
{
    public static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp"
    };

    private static readonly HashSet<string> WindowsNativeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp"
    };

    private readonly AppPaths _paths;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _fileLocks = new(StringComparer.OrdinalIgnoreCase);

    public ImageProcessingService(AppPaths paths)
    {
        _paths = paths;
    }

    public static bool IsSupportedImage(string path)
    {
        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && SupportedExtensions.Contains(ext);
    }

    public async Task<string?> GetOrCreateThumbnailAsync(string sourcePath, int maxWidth = 640, CancellationToken ct = default)
    {
        if (!File.Exists(sourcePath) || !IsSupportedImage(sourcePath))
        {
            return null;
        }

        var fi = new FileInfo(sourcePath);
        string key = ComputeSha256Hex($"{sourcePath}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}|{maxWidth}|v2");
        string thumbPath = Path.Combine(_paths.ThumbnailsDirectory, key + ".jpg");

        if (File.Exists(thumbPath))
        {
            return thumbPath;
        }

        var gate = _fileLocks.GetOrAdd(thumbPath, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (File.Exists(thumbPath))
            {
                return thumbPath;
            }

            _paths.EnsureDirectories();
            using Image image = await Image.LoadAsync(sourcePath, ct);
            image.Mutate(ctx =>
            {
                ctx.AutoOrient();
                ctx.Resize(new ResizeOptions
                {
                    Mode = ResizeMode.Max,
                    Size = new Size(maxWidth, maxWidth),
                    Sampler = KnownResamplers.Lanczos3
                });
            });

            string tmp = thumbPath + ".tmp";
            await image.SaveAsJpegAsync(tmp, new JpegEncoder { Quality = 92 }, ct);
            File.Move(tmp, thumbPath, overwrite: true);
            return thumbPath;
        }
        catch
        {
            return null;
        }
        finally
        {
            gate.Release();
            _fileLocks.TryRemove(thumbPath, out _);
        }
    }

    public async Task<string> PrepareWallpaperForMonitorAsync(
        string sourcePath,
        MonitorInfo monitor,
        FitMode fitMode,
        string backgroundHex,
        bool forcePreRender = false,
        bool ambientBlurFill = false,
        CancellationToken ct = default)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("Image introuvable.", sourcePath);
        }

        string ext = Path.GetExtension(sourcePath);
        bool isNative = WindowsNativeExtensions.Contains(ext);
        bool hasNonNormalExif = HasNonNormalExifOrientation(sourcePath);

        // If native format, no EXIF orientation issue, Fill mode, and not forced to pre-render, pass original directly
        if (isNative && !hasNonNormalExif && fitMode == FitMode.Fill && !forcePreRender && !ambientBlurFill)
        {
            return sourcePath;
        }

        var fi = new FileInfo(sourcePath);
        string key = ComputeSha256Hex(
            $"{sourcePath}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}|{monitor.Width}x{monitor.Height}|{fitMode}|{backgroundHex}|blur={ambientBlurFill}|trim3");
        string renderedPath = Path.Combine(_paths.RenderedDirectory, key + ".jpg");

        if (File.Exists(renderedPath))
        {
            File.SetLastWriteTimeUtc(renderedPath, DateTime.UtcNow);
            return renderedPath;
        }

        _paths.EnsureDirectories();
        Color bgColor = ParseHexColor(backgroundHex);

        using Image<Rgba32> src = await Image.LoadAsync<Rgba32>(sourcePath, ct);
        src.Mutate(ctx => ctx.AutoOrient());

        bool trimmedBakedBars = false;
        if (fitMode == FitMode.Fit || fitMode == FitMode.Center || ambientBlurFill)
        {
            trimmedBakedBars = TryTrimBlackLetterboxBars(src);
        }

        FitMode effectiveMode = (fitMode == FitMode.Fill && ambientBlurFill && trimmedBakedBars)
            ? FitMode.Fit
            : fitMode;

        int targetW = Math.Max(1, monitor.Width);
        int targetH = Math.Max(1, monitor.Height);

        using var canvas = new Image<Rgba32>(targetW, targetH, bgColor);

        if (ambientBlurFill && (effectiveMode == FitMode.Fit || effectiveMode == FitMode.Center))
        {
            int blurW = Math.Max(64, targetW / 4);
            int blurH = Math.Max(64, targetH / 4);
            using var ambient = src.Clone(ctx =>
            {
                ctx.Resize(new ResizeOptions
                {
                    Size = new Size(blurW, blurH),
                    Mode = ResizeMode.Crop,
                    Sampler = KnownResamplers.Bicubic
                });
                ctx.GaussianBlur(7f);
                ctx.Brightness(0.72f);
                ctx.Saturate(1.15f);
                ctx.Resize(new ResizeOptions
                {
                    Size = new Size(targetW, targetH),
                    Mode = ResizeMode.Stretch,
                    Sampler = KnownResamplers.Bicubic
                });
            });
            canvas.Mutate(ctx => ctx.DrawImage(ambient, new Point(0, 0), 1f));
        }

        switch (effectiveMode)
        {
            case FitMode.Fill:
                src.Mutate(ctx => ctx.Resize(new ResizeOptions
                {
                    Size = new Size(targetW, targetH),
                    Mode = ResizeMode.Crop,
                    Sampler = KnownResamplers.Lanczos3
                }));
                canvas.Mutate(ctx => ctx.DrawImage(src, new Point(0, 0), 1f));
                break;

            case FitMode.Fit:
                src.Mutate(ctx => ctx.Resize(new ResizeOptions
                {
                    Size = new Size(targetW, targetH),
                    Mode = ResizeMode.Max,
                    Sampler = KnownResamplers.Lanczos3
                }));
                int fitX = (targetW - src.Width) / 2;
                int fitY = (targetH - src.Height) / 2;
                canvas.Mutate(ctx => ctx.DrawImage(src, new Point(fitX, fitY), 1f));
                break;

            case FitMode.Stretch:
                src.Mutate(ctx => ctx.Resize(new ResizeOptions
                {
                    Size = new Size(targetW, targetH),
                    Mode = ResizeMode.Stretch,
                    Sampler = KnownResamplers.Lanczos3
                }));
                canvas.Mutate(ctx => ctx.DrawImage(src, new Point(0, 0), 1f));
                break;

            case FitMode.Center:
                int srcX = Math.Max(0, (src.Width - targetW) / 2);
                int srcY = Math.Max(0, (src.Height - targetH) / 2);
                int copyW = Math.Min(src.Width, targetW);
                int copyH = Math.Min(src.Height, targetH);
                if (src.Width > targetW || src.Height > targetH)
                {
                    src.Mutate(ctx => ctx.Crop(new Rectangle(srcX, srcY, copyW, copyH)));
                }
                int dstX = (targetW - src.Width) / 2;
                int dstY = (targetH - src.Height) / 2;
                canvas.Mutate(ctx => ctx.DrawImage(src, new Point(dstX, dstY), 1f));
                break;
        }

        string tmp = renderedPath + ".tmp";
        await canvas.SaveAsJpegAsync(tmp, new JpegEncoder { Quality = 95 }, ct);
        File.Move(tmp, renderedPath, overwrite: true);

        CleanupOldRenderedFiles(maxKeep: 60);
        return renderedPath;
    }

    public static (int Width, int Height)? TryIdentifyDimensions(string path)
    {
        try
        {
            var info = Image.Identify(path);
            if (info is null) return null;

            int w = info.Width;
            int h = info.Height;
            if (IsSwappedOrientation(info.Metadata.ExifProfile))
            {
                (w, h) = (h, w);
            }
            return (w, h);
        }
        catch
        {
            return null;
        }
    }

    public static bool HasNonNormalExifOrientation(string path)
    {
        try
        {
            var info = Image.Identify(path);
            if (info?.Metadata.ExifProfile is null) return false;
            if (info.Metadata.ExifProfile.TryGetValue(ExifTag.Orientation, out var val))
            {
                return val.Value != 1;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    public (int ThumbCount, long ThumbBytes, int RenderedCount, long RenderedBytes) GetCacheStats()
    {
        static (int Count, long Bytes) StatDir(string dir)
        {
            if (!Directory.Exists(dir)) return (0, 0);
            var files = new DirectoryInfo(dir).GetFiles();
            long sum = 0;
            foreach (var f in files) sum += f.Length;
            return (files.Length, sum);
        }

        var t = StatDir(_paths.ThumbnailsDirectory);
        var r = StatDir(_paths.RenderedDirectory);
        return (t.Count, t.Bytes, r.Count, r.Bytes);
    }

    public void ClearCache(IEnumerable<string?>? protectedPaths = null)
    {
        var keepSet = new HashSet<string>(
            (protectedPaths ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.GetFullPath(p!)),
            StringComparer.OrdinalIgnoreCase);
        ClearDirectory(_paths.ThumbnailsDirectory, null);
        ClearDirectory(_paths.RenderedDirectory, keepSet);
    }

    private static void ClearDirectory(string dir, HashSet<string>? keepSet)
    {
        if (!Directory.Exists(dir)) return;
        foreach (string file in Directory.GetFiles(dir))
        {
            if (keepSet is not null && keepSet.Contains(Path.GetFullPath(file)))
            {
                continue;
            }
            try { File.Delete(file); } catch { }
        }
    }

    private void CleanupOldRenderedFiles(int maxKeep)
    {
        try
        {
            var files = new DirectoryInfo(_paths.RenderedDirectory)
                .GetFiles("*.jpg")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(maxKeep)
                .ToList();

            foreach (var f in files)
            {
                try { f.Delete(); } catch { }
            }
        }
        catch
        {
        }
    }

    private static bool IsSwappedOrientation(ExifProfile? exif)
    {
        if (exif is null) return false;
        if (exif.TryGetValue(ExifTag.Orientation, out var val))
        {
            return val.Value is 5 or 6 or 7 or 8;
        }
        return false;
    }

    internal static bool TryTrimBlackLetterboxBars(Image<Rgba32> src)
    {
        int w = src.Width;
        int h = src.Height;
        if (w < 64 || h < 64)
        {
            return false;
        }

        const byte blackThreshold = 8;
        const int minBarPixels = 16;
        int stepX = Math.Max(1, w / 160);
        int stepY = Math.Max(1, h / 160);

        int top = 0;
        int bottom = 0;
        int left = 0;
        int right = 0;

        src.ProcessPixelRows(accessor =>
        {
            for (; top < h; top++)
            {
                var row = accessor.GetRowSpan(top);
                var last = row[w - 1];
                bool allBlack = last.R <= blackThreshold && last.G <= blackThreshold && last.B <= blackThreshold;
                if (allBlack)
                {
                    for (int x = 0; x < w; x += stepX)
                    {
                        var p = row[x];
                        if (p.R > blackThreshold || p.G > blackThreshold || p.B > blackThreshold)
                        {
                            allBlack = false;
                            break;
                        }
                    }
                }
                if (!allBlack) break;
            }

            for (; bottom < h - top; bottom++)
            {
                var row = accessor.GetRowSpan(h - 1 - bottom);
                var last = row[w - 1];
                bool allBlack = last.R <= blackThreshold && last.G <= blackThreshold && last.B <= blackThreshold;
                if (allBlack)
                {
                    for (int x = 0; x < w; x += stepX)
                    {
                        var p = row[x];
                        if (p.R > blackThreshold || p.G > blackThreshold || p.B > blackThreshold)
                        {
                            allBlack = false;
                            break;
                        }
                    }
                }
                if (!allBlack) break;
            }

            if (top < minBarPixels || bottom < minBarPixels || (h - top - bottom) < h / 4)
            {
                top = 0;
                bottom = 0;
            }

            int yStart = top;
            int yEnd = h - bottom;

            for (; left < w; left++)
            {
                var last = accessor.GetRowSpan(yEnd - 1)[left];
                bool allBlack = last.R <= blackThreshold && last.G <= blackThreshold && last.B <= blackThreshold;
                if (allBlack)
                {
                    for (int y = yStart; y < yEnd; y += stepY)
                    {
                        var p = accessor.GetRowSpan(y)[left];
                        if (p.R > blackThreshold || p.G > blackThreshold || p.B > blackThreshold)
                        {
                            allBlack = false;
                            break;
                        }
                    }
                }
                if (!allBlack) break;
            }

            for (; right < w - left; right++)
            {
                int colX = w - 1 - right;
                var last = accessor.GetRowSpan(yEnd - 1)[colX];
                bool allBlack = last.R <= blackThreshold && last.G <= blackThreshold && last.B <= blackThreshold;
                if (allBlack)
                {
                    for (int y = yStart; y < yEnd; y += stepY)
                    {
                        var p = accessor.GetRowSpan(y)[colX];
                        if (p.R > blackThreshold || p.G > blackThreshold || p.B > blackThreshold)
                        {
                            allBlack = false;
                            break;
                        }
                    }
                }
                if (!allBlack) break;
            }

            if (left < minBarPixels || right < minBarPixels || (w - left - right) < w / 4)
            {
                left = 0;
                right = 0;
            }
        });

        if (top == 0 && bottom == 0 && left == 0 && right == 0)
        {
            return false;
        }

        src.Mutate(ctx => ctx.Crop(new Rectangle(left, top, w - left - right, h - top - bottom)));
        return true;
    }

    private static Color ParseHexColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && Color.TryParseHex(hex, out var parsed))
        {
            return parsed;
        }
        return Color.FromRgb(13, 11, 20);
    }

    private static string ComputeSha256Hex(string input)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
