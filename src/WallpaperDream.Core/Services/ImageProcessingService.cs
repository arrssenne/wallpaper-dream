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
    private readonly SemaphoreSlim[] _pathLocks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private static readonly ConcurrentDictionary<string, (long Ticks, long Size, int Width, int Height)> _dimensionCache = new(StringComparer.OrdinalIgnoreCase);
    private int _thumbWriteCount;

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
        if (!IsSupportedImage(sourcePath))
        {
            return null;
        }

        return await Task.Run(async () =>
        {
            if (!File.Exists(sourcePath))
            {
                return null;
            }

            var fi = new FileInfo(sourcePath);
            string key = ComputeSha256Hex($"{sourcePath}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}|{maxWidth}|v2");
            string thumbPath = Path.Combine(_paths.ThumbnailsDirectory, key + ".jpg");

            if (File.Exists(thumbPath))
            {
                TouchFileBestEffort(thumbPath);
                return thumbPath;
            }

            var gate = GetPathLock(thumbPath);
            await gate.WaitAsync(ct).ConfigureAwait(false);
            string? tmp = null;
            try
            {
                if (File.Exists(thumbPath))
                {
                    TouchFileBestEffort(thumbPath);
                    return thumbPath;
                }

                _paths.EnsureDirectories();
                using Image image = await Image.LoadAsync(sourcePath, ct).ConfigureAwait(false);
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

                tmp = $"{thumbPath}.{Guid.NewGuid():N}.tmp";
                await image.SaveAsJpegAsync(tmp, new JpegEncoder { Quality = 92 }, ct).ConfigureAwait(false);
                File.Move(tmp, thumbPath, overwrite: true);

                if (Interlocked.Increment(ref _thumbWriteCount) % 25 == 0)
                {
                    CleanupOldThumbnails(maxKeep: 500, maxBytes: 160L * 1024 * 1024);
                }

                return thumbPath;
            }
            catch
            {
                CleanupTempFileBestEffort(tmp);
                return null;
            }
            finally
            {
                gate.Release();
            }
        }, ct).ConfigureAwait(false);
    }

    public Task<string> PrepareWallpaperForMonitorAsync(
        string sourcePath,
        MonitorInfo monitor,
        FitMode fitMode,
        string backgroundHex,
        bool forcePreRender = false,
        bool ambientBlurFill = false,
        CancellationToken ct = default,
        IEnumerable<string?>? protectedRenderedPaths = null)
    {
        return Task.Run(async () =>
        {
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException(Loc.T("Image not found.", "Image introuvable."), sourcePath);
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
                TouchFileBestEffort(renderedPath);
                return renderedPath;
            }

            var gate = GetPathLock(renderedPath);
            await gate.WaitAsync(ct).ConfigureAwait(false);
            string? tmp = null;
            try
            {
                if (File.Exists(renderedPath))
                {
                    TouchFileBestEffort(renderedPath);
                    return renderedPath;
                }

                _paths.EnsureDirectories();
                Color bgColor = ParseHexColor(backgroundHex);

                using Image<Rgba32> src = await Image.LoadAsync<Rgba32>(sourcePath, ct).ConfigureAwait(false);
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

                tmp = $"{renderedPath}.{Guid.NewGuid():N}.tmp";
                await canvas.SaveAsJpegAsync(tmp, new JpegEncoder { Quality = 95 }, ct).ConfigureAwait(false);
                File.Move(tmp, renderedPath, overwrite: true);

                CleanupOldRenderedFiles(maxKeep: 60, protectedRenderedPaths);
                return renderedPath;
            }
            catch
            {
                CleanupTempFileBestEffort(tmp);
                throw;
            }
            finally
            {
                gate.Release();
            }
        }, ct);
    }

    public async Task<Dictionary<int, string>> PreparePanoramicSlicesAsync(
        string sourcePath,
        IReadOnlyList<MonitorInfo> targets,
        IEnumerable<string?>? protectedRenderedPaths = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(targets);

        return await Task.Run(async () =>
        {
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException(Loc.T("Image not found.", "Image introuvable."), sourcePath);
            }

            if (targets.Count == 0)
            {
                throw new ArgumentException(
                    Loc.T("At least one target monitor is required.", "Au moins un moniteur cible est requis."),
                    nameof(targets));
            }

            int minX = targets.Min(m => m.X);
            int minY = targets.Min(m => m.Y);
            int maxX = targets.Max(m => m.X + m.Width);
            int maxY = targets.Max(m => m.Y + m.Height);
            int totalW = Math.Max(1, maxX - minX);
            int totalH = Math.Max(1, maxY - minY);

            string layoutSig = string.Join(";",
                targets.OrderBy(m => m.Index)
                       .Select(m => $"{m.Index}:{m.X},{m.Y},{m.Width}x{m.Height}"));
            var fi = new FileInfo(sourcePath);
            string hash = ComputeSha256Hex(
                $"{sourcePath}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}|{layoutSig}|span1");

            var result = new Dictionary<int, string>(targets.Count);
            var missing = new List<(MonitorInfo Monitor, string OutPath)>();
            foreach (var mon in targets)
            {
                string outPath = Path.Combine(_paths.RenderedDirectory, $"span_{hash}_m{mon.Index}.jpg");
                result[mon.Index] = outPath;
                if (File.Exists(outPath))
                {
                    TouchFileBestEffort(outPath);
                }
                else
                {
                    missing.Add((mon, outPath));
                }
            }

            if (missing.Count == 0)
            {
                return result;
            }

            _paths.EnsureDirectories();
            using Image<Rgba32> src = await Image.LoadAsync<Rgba32>(sourcePath, ct).ConfigureAwait(false);
            src.Mutate(ctx => ctx.AutoOrient());

            int srcW = src.Width;
            int srcH = src.Height;

            double scale = Math.Max(totalW / (double)srcW, totalH / (double)srcH);
            double drawnW = totalW / scale;
            double drawnH = totalH / scale;
            double cropOriginX = (srcW - drawnW) / 2.0;
            double cropOriginY = (srcH - drawnH) / 2.0;

            foreach (var (mon, outPath) in missing)
            {
                ct.ThrowIfCancellationRequested();

                var gate = GetPathLock(outPath);
                await gate.WaitAsync(ct).ConfigureAwait(false);
                string? tmp = null;
                try
                {
                    if (File.Exists(outPath))
                    {
                        TouchFileBestEffort(outPath);
                        continue;
                    }

                    int monW = Math.Max(1, mon.Width);
                    int monH = Math.Max(1, mon.Height);

                    double fx = cropOriginX + (mon.X - minX) / scale;
                    double fy = cropOriginY + (mon.Y - minY) / scale;
                    double fw = monW / scale;
                    double fh = monH / scale;

                    int rx = Math.Clamp((int)Math.Round(fx), 0, Math.Max(0, srcW - 1));
                    int ry = Math.Clamp((int)Math.Round(fy), 0, Math.Max(0, srcH - 1));
                    int rx2 = Math.Clamp((int)Math.Round(fx + fw), rx + 1, srcW);
                    int ry2 = Math.Clamp((int)Math.Round(fy + fh), ry + 1, srcH);
                    var srcRect = new Rectangle(rx, ry, Math.Max(1, rx2 - rx), Math.Max(1, ry2 - ry));

                    using var slice = src.Clone(ctx => ctx
                        .Crop(srcRect)
                        .Resize(new ResizeOptions
                        {
                            Size = new Size(monW, monH),
                            Mode = ResizeMode.Stretch,
                            Sampler = KnownResamplers.Lanczos3
                        }));

                    tmp = $"{outPath}.{Guid.NewGuid():N}.tmp";
                    await slice.SaveAsJpegAsync(tmp, new JpegEncoder { Quality = 95 }, ct).ConfigureAwait(false);
                    File.Move(tmp, outPath, overwrite: true);
                }
                catch
                {
                    CleanupTempFileBestEffort(tmp);
                    throw;
                }
                finally
                {
                    gate.Release();
                }
            }

            CleanupOldRenderedFiles(60, (protectedRenderedPaths ?? []).Concat(result.Values));
            return result;
        }, ct).ConfigureAwait(false);
    }

    public static (int Width, int Height)? TryIdentifyDimensionsCached(string filePath, long lastWriteTicks, long fileSize)
    {
        if (_dimensionCache.TryGetValue(filePath, out var cached) &&
            cached.Ticks == lastWriteTicks &&
            cached.Size == fileSize)
        {
            return (cached.Width, cached.Height);
        }

        var dims = TryIdentifyDimensions(filePath);
        if (dims is not null)
        {
            if (_dimensionCache.Count > 12000)
            {
                _dimensionCache.Clear();
            }
            _dimensionCache[filePath] = (lastWriteTicks, fileSize, dims.Value.Width, dims.Value.Height);
        }

        return dims;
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
        var keepSet = BuildNormalizedPathSet(protectedPaths);
        ClearDirectory(_paths.ThumbnailsDirectory, null);
        ClearDirectory(_paths.RenderedDirectory, keepSet);
    }

    private static HashSet<string> BuildNormalizedPathSet(IEnumerable<string?>? paths)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (paths is null) return set;

        foreach (string? p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            try
            {
                set.Add(Path.GetFullPath(p));
            }
            catch
            {
            }
        }
        return set;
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

    private SemaphoreSlim GetPathLock(string path)
    {
        int hash = StringComparer.OrdinalIgnoreCase.GetHashCode(Path.GetFullPath(path));
        return _pathLocks[hash & 0x3F];
    }

    private static void TouchFileBestEffort(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch
        {
        }
    }

    private static void CleanupTempFileBestEffort(string? tempPath)
    {
        if (string.IsNullOrEmpty(tempPath)) return;
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch
        {
        }
    }

    private void CleanupOldThumbnails(int maxKeep, long maxBytes)
    {
        try
        {
            if (!Directory.Exists(_paths.ThumbnailsDirectory)) return;
            var files = new DirectoryInfo(_paths.ThumbnailsDirectory)
                .GetFiles("*.jpg")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

            long cumulativeBytes = 0;
            bool limitReached = false;
            for (int i = 0; i < files.Count; i++)
            {
                var file = files[i];
                if (!limitReached && i < maxKeep)
                {
                    long length = file.Length;
                    if (cumulativeBytes + length <= maxBytes)
                    {
                        cumulativeBytes += length;
                        continue;
                    }
                    limitReached = true;
                }

                try { file.Delete(); } catch { }
            }
        }
        catch
        {
        }
    }

    public void CleanupOldRenderedFiles(int maxKeep, IEnumerable<string?>? protectedPaths = null)
    {
        try
        {
            if (!Directory.Exists(_paths.RenderedDirectory)) return;

            var keepSet = BuildNormalizedPathSet(protectedPaths);
            var files = new DirectoryInfo(_paths.RenderedDirectory)
                .GetFiles("*.jpg")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(maxKeep)
                .ToList();

            foreach (var f in files)
            {
                if (keepSet.Contains(Path.GetFullPath(f.FullName)))
                {
                    continue;
                }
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
