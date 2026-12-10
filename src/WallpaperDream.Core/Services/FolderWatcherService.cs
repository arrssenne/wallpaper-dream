using System.Collections.Concurrent;
using WallpaperDream.Core.Models;

namespace WallpaperDream.Core.Services;

public sealed class FolderWatcherService : IDisposable
{
    private sealed record WatchedEntry(string Path, bool IncludeSubdirectories);

    private readonly ImageProcessingService _imageService;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private List<WatchedEntry> _currentEntries = [];

    public event Action<string>? FolderImagesChanged;

    public FolderWatcherService(ImageProcessingService imageService)
    {
        _imageService = imageService;
    }

    public void UpdateWatchedFolders(IEnumerable<WallpaperFolderConfig> folders)
    {
        var desired = folders
            .Where(f => !string.IsNullOrWhiteSpace(f.Path) && Directory.Exists(f.Path))
            .GroupBy(f => Path.GetFullPath(f.Path), StringComparer.OrdinalIgnoreCase)
            .Select(g => new WatchedEntry(g.Key, g.Any(x => x.IncludeSubdirectories)))
            .OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        lock (_sync)
        {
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
                InternalBufferSize = 32 * 1024,
                EnableRaisingEvents = true
            };

            watcher.Created += (_, e) => ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: false);
            watcher.Changed += (_, e) => ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: false);
            watcher.Renamed += (_, e) => ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: false);
            watcher.Deleted += (_, e) => ScheduleFileProcessing(entry.Path, e.FullPath, isDelete: true);
            watcher.Error += (_, _) =>
            {
                lock (_sync)
                {
                    if (_watchers.Remove(watcher))
                    {
                        try { watcher.Dispose(); } catch { }
                        if (Directory.Exists(entry.Path))
                        {
                            StartWatcherLocked(entry);
                        }
                    }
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
        if (!ImageProcessingService.IsSupportedImage(fullPath))
        {
            return;
        }

        var newCts = new CancellationTokenSource();
        var oldCts = _pending.AddOrUpdate(fullPath, newCts, (_, prev) =>
        {
            try { prev.Cancel(); } catch { }
            prev.Dispose();
            return newCts;
        });
        if (!ReferenceEquals(oldCts, newCts))
        {
            // replaced previous CTS
        }

        _ = Task.Run(async () =>
        {
            var token = newCts.Token;
            try
            {
                await Task.Delay(250, token);
                if (!isDelete)
                {
                    bool ready = await WaitForFileUnlockedAsync(fullPath, token);
                    if (!ready) return;
                    await _imageService.GetOrCreateThumbnailAsync(fullPath, 320, token);
                }

                if (!token.IsCancellationRequested)
                {
                    FolderImagesChanged?.Invoke(rootFolder);
                }
            }
            catch (OperationCanceledException)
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

    private static async Task<bool> WaitForFileUnlockedAsync(string path, CancellationToken ct)
    {
        int[] delaysMs = [150, 250, 400, 600, 1000, 1500, 2000, 2000];
        foreach (int delay in delaysMs)
        {
            if (ct.IsCancellationRequested) return false;
            if (!File.Exists(path)) return false;

            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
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
        lock (_sync)
        {
            ClearWatchersLocked();
        }

        foreach (var kv in _pending)
        {
            try { kv.Value.Cancel(); kv.Value.Dispose(); } catch { }
        }
        _pending.Clear();
    }
}
