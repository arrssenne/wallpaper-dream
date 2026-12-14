using System.Collections.Concurrent;
using WallpaperDream.Core.Models;

namespace WallpaperDream.Core.Services;

public sealed class FolderWatcherService : IDisposable
{
    private sealed record WatchedEntry(string Path, bool IncludeSubdirectories);

    private readonly ImageProcessingService _imageService;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _folderDebounce = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _prewarmGate = new(2, 2);
    private readonly object _sync = new();
    private List<WatchedEntry> _currentEntries = [];
    private volatile bool _disposed;

    public event Action<string>? FolderImagesChanged;

    public FolderWatcherService(ImageProcessingService imageService)
    {
        _imageService = imageService;
    }

    public void UpdateWatchedFolders(IEnumerable<WallpaperFolderConfig> folders)
    {
        if (_disposed) return;

        var desired = folders
            .Where(f => !string.IsNullOrWhiteSpace(f.Path) && Directory.Exists(f.Path))
            .GroupBy(f => Path.GetFullPath(f.Path), StringComparer.OrdinalIgnoreCase)
            .Select(g => new WatchedEntry(g.Key, g.Any(x => x.IncludeSubdirectories)))
            .OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        lock (_sync)
        {
            if (_disposed) return;

            if (_currentEntries.Count == desired.Count &&
                _currentEntries.Zip(desired).All(p =>
                    string.Equals(p.First.Path, p.Second.Path, StringComparison.OrdinalIgnoreCase) &&
                    p.First.IncludeSubdirectories == p.Second.IncludeSubdirectories))
            {
                return;
            }

            ClearWatchersLocked();
            _currentEntries = desired;

            foreach (var entry in desired)
            {
                StartWatcherLocked(entry);
            }
        }
    }

    private void StartWatcherLocked(WatchedEntry entry)
    {
        try
        {
            var watcher = new FileSystemWatcher(entry.Path)
            {
                IncludeSubdirectories = entry.IncludeSubdirectories,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
                EnableRaisingEvents = true
            };

            watcher.Created += (_, e) => ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: false);
            watcher.Changed += (_, e) => ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: false);
            watcher.Renamed += (_, e) =>
            {
                if (ImageProcessingService.IsSupportedImage(e.OldFullPath))
                {
                    if (_pending.TryRemove(e.OldFullPath, out var oldCts))
                    {
                        try { oldCts.Cancel(); } catch { }
                    }
                    ScheduleFolderRefresh(entry.Path);
                }

                if (ImageProcessingService.IsSupportedImage(e.FullPath))
                {
                    ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: false);
                }
            };
            watcher.Deleted += (_, e) => ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: true);
            watcher.Error += (_, _) =>
            {
                if (_disposed) return;

                bool restarted = false;
                lock (_sync)
                {
                    if (_disposed) return;
                    if (_watchers.Remove(watcher))
                    {
                        try { watcher.Dispose(); } catch { }
                        if (Directory.Exists(entry.Path))
                        {
                            StartWatcherLocked(entry);
                            restarted = true;
                        }
                        else
                        {
                            _currentEntries.RemoveAll(e =>
                                string.Equals(e.Path, entry.Path, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }

                if (restarted)
                {
                    ScheduleFolderRefresh(entry.Path);
                }
            };

            _watchers.Add(watcher);
        }
        catch
        {
        }
    }

    private void ScheduleFileProcessing(string rootFolder, string fullPath, bool isDelete)
    {
        if (_disposed || !ImageProcessingService.IsSupportedImage(fullPath))
        {
            return;
        }

        var newCts = new CancellationTokenSource();
        CancellationToken token = newCts.Token;

        _pending.AddOrUpdate(fullPath, newCts, (_, prev) =>
        {
            try { prev.Cancel(); } catch { }
            return newCts;
        });

        _ = Task.Run(async () =>
        {
            try
            {
                if (_disposed || token.IsCancellationRequested) return;

                await Task.Delay(250, token);
                if (_disposed || token.IsCancellationRequested) return;

                if (!isDelete)
                {
                    bool ready = await WaitForFileUnlockedAsync(fullPath, token);
                    if (!ready || _disposed || token.IsCancellationRequested) return;

                    bool gateAcquired = false;
                    try
                    {
                        await _prewarmGate.WaitAsync(token);
                        gateAcquired = true;
                        if (_disposed || token.IsCancellationRequested) return;
                        await _imageService.GetOrCreateThumbnailAsync(fullPath, 640, token);
                    }
                    finally
                    {
                        if (gateAcquired)
                        {
                            try { _prewarmGate.Release(); } catch (ObjectDisposedException) { }
                        }
                    }
                }

                if (!_disposed && !token.IsCancellationRequested)
                {
                    ScheduleFolderRefresh(rootFolder);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch
            {
            }
            finally
            {
                _pending.TryRemove(new KeyValuePair<string, CancellationTokenSource>(fullPath, newCts));
                newCts.Dispose();
            }
        });
    }

    private void ScheduleFolderRefresh(string rootFolder)
    {
        if (_disposed) return;

        var newCts = new CancellationTokenSource();
        CancellationToken token = newCts.Token;

        _folderDebounce.AddOrUpdate(rootFolder, newCts, (_, prev) =>
        {
            try { prev.Cancel(); } catch { }
            return newCts;
        });

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(350, token);
                if (_disposed || token.IsCancellationRequested) return;
                FolderImagesChanged?.Invoke(rootFolder);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                _folderDebounce.TryRemove(new KeyValuePair<string, CancellationTokenSource>(rootFolder, newCts));
                newCts.Dispose();
            }
        });
    }

    private static async Task<bool> WaitForFileUnlockedAsync(string path, CancellationToken ct)
    {
        int[] delaysMs = [150, 250, 400, 600, 1000, 1500, 2000, 2000];
        foreach (int delay in delaysMs)
        {
            if (ct.IsCancellationRequested) return false;
            if (!File.Exists(path)) return false;

            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > 0)
                {
                    return true;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            await Task.Delay(delay, ct);
        }

        return File.Exists(path);
    }

    private void ClearWatchersLocked()
    {
        foreach (var w in _watchers)
        {
            try
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
            }
            catch
            {
            }
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_sync)
        {
            ClearWatchersLocked();
        }

        foreach (var kv in _pending)
        {
            try { kv.Value.Cancel(); } catch { }
        }

        foreach (var kv in _folderDebounce)
        {
            try { kv.Value.Cancel(); } catch { }
        }

        try { _prewarmGate.Dispose(); } catch { }
    }
}
