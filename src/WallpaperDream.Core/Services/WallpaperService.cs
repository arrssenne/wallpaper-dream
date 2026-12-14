using System.Collections.Concurrent;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Native;

namespace WallpaperDream.Core.Services;

public sealed class WallpaperService : IDisposable
{
    private readonly IDesktopWallpaperBackend _backend;
    private readonly ConfigService _configService;
    private readonly ImageProcessingService _imageService;
    private readonly FolderWatcherService _watcherService;
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly ConcurrentDictionary<string, string> _knownSourceByDevice = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _lastScreenRotateUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Timers.Timer _rotationTimer;

    private int _rotationTickActive;
    private DateTime _lastGlobalRotateUtc = DateTime.UtcNow;
    private Dictionary<string, string>? _preSafeWallpapersByDevice;
    private bool _wasTimerPausedBeforeSafe;
    private bool _disposed;

    public AppConfig Config { get; private set; }
    public IReadOnlyList<MonitorInfo> Monitors { get; private set; } = [];
    public bool IsTimerPaused { get; private set; }
    public bool IsSafeModeActive { get; private set; }

    public event Action? StateChanged;
    public event Action<string>? StatusMessage;

    public WallpaperService(
        IDesktopWallpaperBackend backend,
        ConfigService configService,
        ImageProcessingService imageService,
        FolderWatcherService watcherService)
    {
        _backend = backend;
        _configService = configService;
        _imageService = imageService;
        _watcherService = watcherService;

        Config = _configService.Load();
        Loc.SetLanguage(Config.Language);
        RefreshMonitors(saveConfig: false);

        _rotationTimer = new System.Timers.Timer(15_000) { AutoReset = true };
        _rotationTimer.Elapsed += async (_, _) => await OnRotationTickAsync();
        _rotationTimer.Start();
    }

    public void RefreshMonitors(bool saveConfig = true)
    {
        var raw = _backend.GetMonitors();
        var ordered = raw
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.X)
            .ThenBy(m => m.Y)
            .ToList();

        var monitors = new List<MonitorInfo>(ordered.Count);
        bool configModified = false;

        for (int i = 0; i < ordered.Count; i++)
        {
            var snap = ordered[i];
            int idx = i + 1;
            var profile = FindOrCreateProfile(snap, idx, ref configModified);

            _knownSourceByDevice.TryGetValue(snap.DevicePath, out string? knownSource);
            if (knownSource is null &&
                !string.IsNullOrWhiteSpace(profile.LastWallpaperPath) &&
                File.Exists(profile.LastWallpaperPath) &&
                !string.IsNullOrWhiteSpace(snap.WindowsWallpaperPath) &&
                snap.WindowsWallpaperPath.Contains(Path.Combine("cache", "rendered"), StringComparison.OrdinalIgnoreCase))
            {
                knownSource = profile.LastWallpaperPath;
                _knownSourceByDevice[snap.DevicePath] = knownSource;
            }
            string? effectivePath = knownSource ?? snap.WindowsWallpaperPath;
            string displayName = !string.IsNullOrWhiteSpace(profile.Alias)
                ? profile.Alias
                : Loc.T($"Screen {idx}", $"Écran {idx}");

            monitors.Add(new MonitorInfo
            {
                Index = idx,
                DevicePath = snap.DevicePath,
                GdiName = snap.GdiName,
                DisplayName = displayName,
                X = snap.X,
                Y = snap.Y,
                Width = snap.Width,
                Height = snap.Height,
                IsPrimary = snap.IsPrimary,
                IsLocked = profile.IsLocked,
                CurrentWallpaperPath = effectivePath,
                WindowsWallpaperPath = snap.WindowsWallpaperPath
            });
        }

        Monitors = monitors;
        ConfigService.EnsureDefaultHotkeys(Config, Math.Max(1, monitors.Count));
        SyncWatchedFolders();

        if (saveConfig && configModified)
        {
            _configService.Save(Config);
        }

        StateChanged?.Invoke();
    }

    private ScreenProfile FindOrCreateProfile(NativeMonitorSnapshot snap, int index, ref bool modified)
    {
        var profile = Config.Screens.FirstOrDefault(s =>
            string.Equals(s.DevicePath, snap.DevicePath, StringComparison.OrdinalIgnoreCase));

        if (profile is null && !string.IsNullOrWhiteSpace(snap.GdiName))
        {
            profile = Config.Screens.FirstOrDefault(s =>
                string.IsNullOrWhiteSpace(s.DevicePath) &&
                string.Equals(s.GdiName, snap.GdiName, StringComparison.OrdinalIgnoreCase));
            if (profile is not null)
            {
                profile.DevicePath = snap.DevicePath;
                modified = true;
            }
        }

        if (profile is null)
        {
            profile = new ScreenProfile
            {
                DevicePath = snap.DevicePath,
                GdiName = snap.GdiName,
                Alias = snap.IsPrimary
                    ? Loc.T($"Screen {index} (Primary)", $"Écran {index} (Principal)")
                    : Loc.T($"Screen {index}", $"Écran {index}")
            };
            Config.Screens.Add(profile);
            modified = true;
        }
        else if (!string.Equals(profile.GdiName, snap.GdiName, StringComparison.OrdinalIgnoreCase))
        {
            profile.GdiName = snap.GdiName;
            modified = true;
        }

        return profile;
    }

    public MonitorInfo? GetMonitor(int screenIndex) =>
        Monitors.FirstOrDefault(m => m.Index == screenIndex);

    public ScreenProfile? GetProfile(MonitorInfo monitor) =>
        Config.Screens.FirstOrDefault(s =>
            string.Equals(s.DevicePath, monitor.DevicePath, StringComparison.OrdinalIgnoreCase));

    public ScreenProfile? GetProfile(int screenIndex)
    {
        var mon = GetMonitor(screenIndex);
        return mon is null ? null : GetProfile(mon);
    }

    public void SaveConfig()
    {
        SyncWatchedFolders();
        _configService.Save(Config);
        RefreshMonitors(saveConfig: false);
    }

    public void SaveUiPreferences()
    {
        _configService.Save(Config);
    }

    public void SyncWatchedFolders()
    {
        var allFolders = Config.Screens.SelectMany(s => s.Folders);
        _watcherService.UpdateWatchedFolders(allFolders);
    }

    public List<WallpaperFolderConfig> ResolveFolders(ScreenProfile profile, string? folderSelector)
    {
        if (profile.Folders.Count == 0)
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(folderSelector) ||
            folderSelector.Equals("ALL", StringComparison.OrdinalIgnoreCase))
        {
            return [.. profile.Folders];
        }

        if (folderSelector.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(profile.ActiveFolderId))
            {
                var active = profile.Folders.FirstOrDefault(f =>
                    f.Id.Equals(profile.ActiveFolderId, StringComparison.OrdinalIgnoreCase));
                if (active is not null) return [active];
            }
            return [.. profile.Folders];
        }

        if (folderSelector.Length == 1 && char.IsAsciiLetter(folderSelector[0]))
        {
            int letterIdx = char.ToUpperInvariant(folderSelector[0]) - 'A';
            return letterIdx >= 0 && letterIdx < profile.Folders.Count
                ? [profile.Folders[letterIdx]]
                : [];
        }

        if (int.TryParse(folderSelector, out int oneBased) && oneBased >= 1 && oneBased <= profile.Folders.Count)
        {
            return [profile.Folders[oneBased - 1]];
        }

        var byIdOrName = profile.Folders.FirstOrDefault(f =>
            f.Id.Equals(folderSelector, StringComparison.OrdinalIgnoreCase) ||
            f.Name.Equals(folderSelector, StringComparison.OrdinalIgnoreCase));

        return byIdOrName is not null ? [byIdOrName] : [];
    }

    public IReadOnlyList<ImageEntry> GetScreenImages(
        int screenIndex,
        string? folderSelector = null,
        PickerSortMode sortMode = PickerSortMode.DateDesc)
    {
        var profile = GetProfile(screenIndex);
        if (profile is null) return [];

        var folders = ResolveFolders(profile, folderSelector);
        var entries = new List<ImageEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder.Path) || !Directory.Exists(folder.Path))
            {
                continue;
            }

            var option = folder.IncludeSubdirectories
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            try
            {
                foreach (string file in Directory.EnumerateFiles(folder.Path, "*.*", option))
                {
                    if (!ImageProcessingService.IsSupportedImage(file)) continue;
                    string full = Path.GetFullPath(file);
                    if (!seen.Add(full)) continue;

                    var fi = new FileInfo(full);
                    entries.Add(new ImageEntry
                    {
                        FilePath = full,
                        FileName = fi.Name,
                        FolderId = folder.Id,
                        FolderName = folder.Name,
                        LastWriteTimeUtc = fi.LastWriteTimeUtc,
                        FileSize = fi.Length
                    });
                }
            }
            catch
            {
            }
        }

        return sortMode switch
        {
            PickerSortMode.NameAsc => entries.OrderBy(e => e.FileName, StringComparer.OrdinalIgnoreCase).ToList(),
            PickerSortMode.Random => Shuffle(entries),
            _ => entries.OrderByDescending(e => e.LastWriteTimeUtc).ThenBy(e => e.FileName, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public async Task<bool> ApplyWallpaperAsync(
        int screenIndex,
        string sourcePath,
        bool recordHistory = true,
        CancellationToken ct = default)
    {
        if (!IsValidLocalImagePath(sourcePath))
        {
            StatusMessage?.Invoke(Loc.T(
                $"Invalid local image path: {sourcePath}",
                $"Chemin d'image local invalide : {sourcePath}"));
            return false;
        }

        if (!File.Exists(sourcePath))
        {
            StatusMessage?.Invoke(Loc.T($"File not found: {sourcePath}", $"Fichier introuvable : {sourcePath}"));
            return false;
        }

        await _applyLock.WaitAsync(ct);
        try
        {
            var monitor = GetMonitor(screenIndex);
            if (monitor is null)
            {
                StatusMessage?.Invoke(Loc.T($"Screen {screenIndex} not found.", $"Écran {screenIndex} introuvable."));
                return false;
            }

            var profile = GetProfile(monitor) ?? new ScreenProfile { DevicePath = monitor.DevicePath };
            bool hasMixedFit = Config.Screens.Any(s => s.FitMode != FitMode.Fill);

            string targetPath = await _imageService.PrepareWallpaperForMonitorAsync(
                sourcePath,
                monitor,
                profile.FitMode,
                profile.BackgroundHex,
                forcePreRender: hasMixedFit,
                ambientBlurFill: profile.AmbientBlurFill,
                ct: ct);

            _backend.SetPosition(DesktopWallpaperPosition.Fill);
            _backend.SetWallpaper(monitor.DevicePath, targetPath);

            _knownSourceByDevice[monitor.DevicePath] = sourcePath;
            monitor.CurrentWallpaperPath = sourcePath;
            monitor.WindowsWallpaperPath = targetPath;
            profile.LastWallpaperPath = sourcePath;

            if (recordHistory)
            {
                PushHistory(profile, sourcePath);
                _configService.Save(Config);
            }
            else
            {
                _configService.Save(Config);
            }

            _lastScreenRotateUtc[monitor.DevicePath] = DateTime.UtcNow;
            IsSafeModeActive = false;
            _preSafeWallpapersByDevice = null;
            StatusMessage?.Invoke(Loc.T(
                $"Screen {screenIndex}: {Path.GetFileName(sourcePath)}",
                $"Écran {screenIndex} : {Path.GetFileName(sourcePath)}"));
            StateChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage?.Invoke(Loc.T(
                $"Error applying to Screen {screenIndex}: {ex.Message}",
                $"Erreur application Écran {screenIndex} : {ex.Message}"));
            return false;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<string?> RandomScreenAsync(
        int screenIndex,
        string? folderSelector = "ACTIVE",
        CancellationToken ct = default)
    {
        var monitor = GetMonitor(screenIndex);
        var profile = monitor is null ? null : GetProfile(monitor);
        if (monitor is null || profile is null)
        {
            return null;
        }

        var allImages = GetScreenImages(screenIndex, folderSelector);
        if (allImages.Count == 0)
        {
            StatusMessage?.Invoke(Loc.T(
                $"No image available for Screen {screenIndex} ({folderSelector ?? "active"}).",
                $"Aucune image disponible pour Écran {screenIndex} ({folderSelector ?? "actif"})."));
            return null;
        }

        var candidates = Shuffle([.. ExcludeRecent(allImages, profile, monitor.CurrentWallpaperPath)]);
        var chosen = profile.OrientationFilter == OrientationFilter.All
            ? candidates[0]
            : candidates.FirstOrDefault(c => MatchesOrientation(c, monitor, profile.OrientationFilter)) ?? candidates[0];

        bool ok = await ApplyWallpaperAsync(screenIndex, chosen.FilePath, recordHistory: true, ct: ct);
        return ok ? chosen.FilePath : null;
    }

    public async Task<Dictionary<int, string?>> RandomAllAsync(CancellationToken ct = default)
    {
        var result = new Dictionary<int, string?>();
        var monitors = Monitors.ToList();
        bool anyUnlocked = false;
        foreach (var monitor in monitors)
        {
            var profile = GetProfile(monitor);
            if (profile?.IsLocked == true)
            {
                result[monitor.Index] = null;
                continue;
            }
            anyUnlocked = true;
            result[monitor.Index] = await RandomScreenAsync(monitor.Index, "ACTIVE", ct);
        }

        if (monitors.Count > 0 && !anyUnlocked)
        {
            StatusMessage?.Invoke(Loc.T(
                "All screens are locked — nothing changed.",
                "Tous les écrans sont verrouillés — aucun changement."));
        }

        _lastGlobalRotateUtc = DateTime.UtcNow;
        return result;
    }

    public Task<Dictionary<int, string?>> ToggleSafeModeAsync(CancellationToken ct = default)
        => IsSafeModeActive ? ExitSafeModeAsync(ct) : ApplySafeModeAsync(ct);

    public async Task<Dictionary<int, string?>> ApplySafeModeAsync(CancellationToken ct = default)
    {
        var safeMap = new Dictionary<int, string>();
        var preSafeSnapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var monitor in Monitors.ToList())
        {
            var prof = GetProfile(monitor);
            string? safePath = prof?.SafeWallpaperPath;
            if (!string.IsNullOrWhiteSpace(safePath) && File.Exists(safePath))
            {
                safeMap[monitor.Index] = safePath;
                if (!IsSafeModeActive)
                {
                    string? prev = !string.IsNullOrWhiteSpace(monitor.CurrentWallpaperPath) && File.Exists(monitor.CurrentWallpaperPath)
                        ? monitor.CurrentWallpaperPath
                        : !string.IsNullOrWhiteSpace(monitor.WindowsWallpaperPath) && File.Exists(monitor.WindowsWallpaperPath)
                            ? monitor.WindowsWallpaperPath
                            : prof?.LastWallpaperPath;
                    if (!string.IsNullOrWhiteSpace(prev) && File.Exists(prev))
                    {
                        preSafeSnapshot[monitor.DevicePath] = prev;
                    }
                }
            }
        }

        if (safeMap.Count == 0)
        {
            StatusMessage?.Invoke(Loc.T(
                "SFW Mode: no base wallpaper configured (Settings tab).",
                "Mode SFW : aucune image de base configurée (onglet Paramètres)."));
            return new Dictionary<int, string?>();
        }

        bool wasSafe = IsSafeModeActive;
        bool wasTimerPaused = wasSafe ? _wasTimerPausedBeforeSafe : IsTimerPaused;
        Dictionary<string, string>? savedSnapshot = wasSafe ? _preSafeWallpapersByDevice : preSafeSnapshot;

        var result = await ApplyBatchAsync(safeMap, recordHistory: false, ct);
        int appliedCount = result.Values.Count(v => !string.IsNullOrWhiteSpace(v));

        if (appliedCount == 0)
        {
            StatusMessage?.Invoke(Loc.T(
                "SFW Mode: no base wallpaper could be applied.",
                "Mode SFW : aucune image de base n'a pu être appliquée."));
            return result;
        }

        _preSafeWallpapersByDevice = savedSnapshot;
        _wasTimerPausedBeforeSafe = wasTimerPaused;
        IsSafeModeActive = true;

        if (Config.SafeModePausesTimer)
        {
            IsTimerPaused = true;
        }

        StatusMessage?.Invoke(Loc.T(
            $"SFW Mode enabled on {appliedCount} screen(s).",
            $"Mode SFW activé sur {appliedCount} écran(s)."));
        StateChanged?.Invoke();
        return result;
    }

    public async Task<Dictionary<int, string?>> ExitSafeModeAsync(CancellationToken ct = default)
    {
        var restoreMap = new Dictionary<int, string>();
        if (_preSafeWallpapersByDevice is not null)
        {
            foreach (var monitor in Monitors.ToList())
            {
                if (_preSafeWallpapersByDevice.TryGetValue(monitor.DevicePath, out string? prevPath) &&
                    !string.IsNullOrWhiteSpace(prevPath) &&
                    File.Exists(prevPath))
                {
                    restoreMap[monitor.Index] = prevPath;
                }
            }
        }

        var result = restoreMap.Count > 0
            ? await ApplyBatchAsync(restoreMap, recordHistory: false, ct)
            : new Dictionary<int, string?>();

        int restoredCount = result.Values.Count(v => !string.IsNullOrWhiteSpace(v));
        _preSafeWallpapersByDevice = null;
        IsSafeModeActive = false;

        if (Config.SafeModePausesTimer && !_wasTimerPausedBeforeSafe)
        {
            IsTimerPaused = false;
            var now = DateTime.UtcNow;
            _lastGlobalRotateUtc = now;
            foreach (var m in Monitors)
            {
                _lastScreenRotateUtc[m.DevicePath] = now;
            }
        }

        StatusMessage?.Invoke(restoredCount > 0
            ? Loc.T($"Normal mode restored on {restoredCount} screen(s).", $"Mode normal restauré sur {restoredCount} écran(s).")
            : Loc.T("SFW Mode disabled.", "Mode SFW désactivé."));
        StateChanged?.Invoke();
        return result;
    }

    private async Task<Dictionary<int, string?>> ApplyBatchAsync(
        IReadOnlyDictionary<int, string> sourcePathsByScreen,
        bool recordHistory,
        CancellationToken ct = default)
    {
        var result = new Dictionary<int, string?>();
        if (sourcePathsByScreen.Count == 0)
        {
            return result;
        }

        await _applyLock.WaitAsync(ct);
        try
        {
            bool hasMixedFit = Config.Screens.Any(s => s.FitMode != FitMode.Fill);
            var prepTasks = new List<(MonitorInfo Monitor, ScreenProfile Profile, string SourcePath, Task<string> TargetTask)>();

            foreach (var (screenIndex, sourcePath) in sourcePathsByScreen)
            {
                var monitor = GetMonitor(screenIndex);
                if (monitor is null || !File.Exists(sourcePath))
                {
                    result[screenIndex] = null;
                    continue;
                }

                var profile = GetProfile(monitor) ?? new ScreenProfile { DevicePath = monitor.DevicePath };
                var task = _imageService.PrepareWallpaperForMonitorAsync(
                    sourcePath,
                    monitor,
                    profile.FitMode,
                    profile.BackgroundHex,
                    forcePreRender: hasMixedFit,
                    ambientBlurFill: profile.AmbientBlurFill,
                    ct: ct);

                prepTasks.Add((monitor, profile, sourcePath, task));
            }

            if (prepTasks.Count == 0)
            {
                return result;
            }

            try
            {
                await Task.WhenAll(prepTasks.Select(t => t.TargetTask));
            }
            catch
            {
                // Vérifié individuellement ci-dessous
            }

            _backend.SetPosition(DesktopWallpaperPosition.Fill);
            var now = DateTime.UtcNow;

            foreach (var (monitor, profile, sourcePath, targetTask) in prepTasks)
            {
                if (!targetTask.IsCompletedSuccessfully)
                {
                    result[monitor.Index] = null;
                    continue;
                }

                string targetPath = targetTask.Result;
                _backend.SetWallpaper(monitor.DevicePath, targetPath);

                _knownSourceByDevice[monitor.DevicePath] = sourcePath;
                monitor.CurrentWallpaperPath = sourcePath;
                monitor.WindowsWallpaperPath = targetPath;
                profile.LastWallpaperPath = sourcePath;

                if (recordHistory)
                {
                    PushHistory(profile, sourcePath);
                }

                _lastScreenRotateUtc[monitor.DevicePath] = now;
                result[monitor.Index] = sourcePath;
            }

            _configService.Save(Config);
            return result;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<string?> ApplySafeModeScreenAsync(int screenIndex, CancellationToken ct = default)
    {
        var monitor = GetMonitor(screenIndex);
        var prof = monitor is null ? null : GetProfile(monitor);
        if (monitor is null || prof is null)
        {
            return null;
        }

        string? safePath = prof.SafeWallpaperPath;
        if (string.IsNullOrWhiteSpace(safePath) || !File.Exists(safePath))
        {
            StatusMessage?.Invoke(Loc.T(
                $"SFW Mode: no base wallpaper set for Screen {screenIndex}.",
                $"Mode SFW : aucune image de base définie pour Écran {screenIndex}."));
            return null;
        }

        bool ok = await ApplyWallpaperAsync(screenIndex, safePath, recordHistory: true, ct: ct);
        if (ok)
        {
            StatusMessage?.Invoke(Loc.T(
                $"SFW wallpaper applied to Screen {screenIndex}: {Path.GetFileName(safePath)}",
                $"Fond SFW appliqué sur Écran {screenIndex} : {Path.GetFileName(safePath)}"));
        }
        return ok ? safePath : null;
    }

    public async Task<bool> ReapplyCurrentWallpaperAsync(int screenIndex, CancellationToken ct = default)
    {
        var monitor = GetMonitor(screenIndex);
        if (monitor is null) return false;
        var prof = GetProfile(monitor);
        string? source = monitor.CurrentWallpaperPath ?? prof?.LastWallpaperPath ?? monitor.WindowsWallpaperPath;
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
        {
            return false;
        }
        return await ApplyWallpaperAsync(screenIndex, source, recordHistory: false, ct: ct);
    }

    public int CaptureCurrentAsSafeMode()
    {
        int count = 0;
        foreach (var monitor in Monitors)
        {
            var prof = GetProfile(monitor);
            string? current = monitor.CurrentWallpaperPath ?? monitor.WindowsWallpaperPath;
            if (prof is not null && !string.IsNullOrWhiteSpace(current) && File.Exists(current))
            {
                prof.SafeWallpaperPath = current;
                count++;
            }
        }

        _configService.Save(Config);
        StatusMessage?.Invoke(Loc.T(
            $"SFW Mode: {count} current wallpaper(s) saved as base wallpapers.",
            $"Mode SFW : {count} fond(s) actuel(s) enregistré(s) comme fonds de base."));
        StateChanged?.Invoke();
        return count;
    }

    public async Task<string?> PreviousWallpaperAsync(int screenIndex, CancellationToken ct = default)
    {
        var monitor = GetMonitor(screenIndex);
        var profile = monitor is null ? null : GetProfile(monitor);
        if (monitor is null || profile is null || profile.History.Count < 2)
        {
            return null;
        }

        int cursor = profile.HistoryCursor;
        if (cursor < 0 || cursor >= profile.History.Count)
        {
            cursor = profile.History.Count - 1;
        }

        while (cursor > 0)
        {
            cursor--;
            string candidate = profile.History[cursor];
            if (File.Exists(candidate))
            {
                profile.HistoryCursor = cursor;
                _configService.Save(Config);
                bool ok = await ApplyWallpaperAsync(screenIndex, candidate, recordHistory: false, ct: ct);
                return ok ? candidate : null;
            }
        }

        return null;
    }

    public async Task<string?> NextWallpaperAsync(int screenIndex, CancellationToken ct = default)
    {
        var monitor = GetMonitor(screenIndex);
        var profile = monitor is null ? null : GetProfile(monitor);
        if (monitor is null ||
            profile is null ||
            profile.History.Count < 2 ||
            profile.HistoryCursor < 0 ||
            profile.HistoryCursor >= profile.History.Count - 1)
        {
            return null;
        }

        int cursor = profile.HistoryCursor;
        while (cursor < profile.History.Count - 1)
        {
            cursor++;
            string candidate = profile.History[cursor];
            if (File.Exists(candidate))
            {
                profile.HistoryCursor = cursor;
                _configService.Save(Config);
                bool ok = await ApplyWallpaperAsync(screenIndex, candidate, recordHistory: false, ct: ct);
                return ok ? candidate : null;
            }
        }

        return null;
    }

    public WallpaperScene SaveCurrentAsScene(string name)
    {
        string trimmed = string.IsNullOrWhiteSpace(name) ? "Scene" : name.Trim();
        var snapshot = CaptureCurrentWallpapersByDevice();

        var existing = Config.Scenes.FirstOrDefault(s =>
            string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase));

        WallpaperScene scene;
        if (existing is not null)
        {
            existing.WallpapersByDevice = snapshot;
            existing.UpdatedAtUtc = DateTime.UtcNow;
            scene = existing;
        }
        else
        {
            scene = new WallpaperScene
            {
                Name = trimmed,
                WallpapersByDevice = snapshot,
                UpdatedAtUtc = DateTime.UtcNow
            };
            Config.Scenes.Add(scene);
        }

        ConfigService.EnsureDefaultHotkeys(Config, Math.Max(1, Monitors.Count));
        _configService.Save(Config);
        StatusMessage?.Invoke(Loc.T(
            $"Scene '{scene.Name}' saved ({snapshot.Count} screen(s)).",
            $"Scène « {scene.Name} » enregistrée ({snapshot.Count} écran(s))."));
        StateChanged?.Invoke();
        return scene;
    }

    public bool UpdateSceneWithCurrent(string sceneId)
    {
        var scene = Config.Scenes.FirstOrDefault(s =>
            string.Equals(s.Id, sceneId, StringComparison.OrdinalIgnoreCase));
        if (scene is null) return false;

        var snapshot = CaptureCurrentWallpapersByDevice();
        scene.WallpapersByDevice = snapshot;
        scene.UpdatedAtUtc = DateTime.UtcNow;
        _configService.Save(Config);
        StatusMessage?.Invoke(Loc.T(
            $"Scene '{scene.Name}' updated ({snapshot.Count} screen(s)).",
            $"Scène « {scene.Name} » mise à jour ({snapshot.Count} écran(s))."));
        StateChanged?.Invoke();
        return true;
    }

    public bool RenameScene(string sceneId, string newName)
    {
        string trimmed = newName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed)) return false;

        var scene = Config.Scenes.FirstOrDefault(s =>
            string.Equals(s.Id, sceneId, StringComparison.OrdinalIgnoreCase));
        if (scene is null) return false;

        scene.Name = trimmed;
        scene.UpdatedAtUtc = DateTime.UtcNow;
        ConfigService.EnsureDefaultHotkeys(Config, Math.Max(1, Monitors.Count));
        _configService.Save(Config);
        StateChanged?.Invoke();
        return true;
    }

    public bool DeleteScene(string sceneId)
    {
        int removed = Config.Scenes.RemoveAll(s =>
            string.Equals(s.Id, sceneId, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) return false;

        ConfigService.EnsureDefaultHotkeys(Config, Math.Max(1, Monitors.Count));
        _configService.Save(Config);
        StateChanged?.Invoke();
        return true;
    }

    public async Task<Dictionary<int, string?>> ApplySceneAsync(string idOrName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idOrName))
        {
            return new Dictionary<int, string?>();
        }

        var scene = Config.Scenes.FirstOrDefault(s =>
            string.Equals(s.Id, idOrName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s.Name, idOrName, StringComparison.OrdinalIgnoreCase));
        if (scene is null)
        {
            return new Dictionary<int, string?>();
        }

        var map = new Dictionary<int, string>();
        foreach (var mon in Monitors.ToList())
        {
            if (scene.WallpapersByDevice.TryGetValue(mon.DevicePath, out string? path) &&
                !string.IsNullOrWhiteSpace(path) &&
                IsValidLocalImagePath(path) &&
                File.Exists(path))
            {
                map[mon.Index] = path;
            }
        }

        var result = await ApplyBatchAsync(map, recordHistory: true, ct);
        int count = result.Values.Count(v => !string.IsNullOrWhiteSpace(v));

        IsSafeModeActive = false;
        _preSafeWallpapersByDevice = null;

        StatusMessage?.Invoke(Loc.T(
            $"Scene '{scene.Name}' applied ({count} screen(s)).",
            $"Scène « {scene.Name} » appliquée ({count} écran(s))."));
        StateChanged?.Invoke();
        return result;
    }

    private Dictionary<string, string> CaptureCurrentWallpapersByDevice()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var monitor in Monitors)
        {
            string? current = monitor.CurrentWallpaperPath ?? monitor.WindowsWallpaperPath;
            if (!string.IsNullOrWhiteSpace(current) && File.Exists(current))
            {
                map[monitor.DevicePath] = current;
            }
        }
        return map;
    }

    public void PauseTimer()
    {
        IsTimerPaused = true;
        StateChanged?.Invoke();
    }

    public void ResumeTimer()
    {
        IsTimerPaused = false;
        _lastGlobalRotateUtc = DateTime.UtcNow;
        foreach (var m in Monitors)
        {
            _lastScreenRotateUtc[m.DevicePath] = DateTime.UtcNow;
        }
        StateChanged?.Invoke();
    }

    public bool ToggleTimerPause()
    {
        if (IsTimerPaused) ResumeTimer();
        else PauseTimer();
        return IsTimerPaused;
    }

    public bool SetScreenLock(int screenIndex, bool locked)
    {
        var monitor = GetMonitor(screenIndex);
        if (monitor is null) return false;

        var profile = GetProfile(monitor);
        if (profile is null) return false;

        profile.IsLocked = locked;
        monitor.IsLocked = locked;
        _configService.Save(Config);

        StatusMessage?.Invoke(locked
            ? Loc.T(
                $"Screen {screenIndex} locked (skipped by global random & timer).",
                $"Écran {screenIndex} verrouillé (ignoré par l'aléatoire global et la minuterie).")
            : Loc.T(
                $"Screen {screenIndex} unlocked.",
                $"Écran {screenIndex} déverrouillé."));

        StateChanged?.Invoke();
        return locked;
    }

    public bool ToggleScreenLock(int screenIndex)
    {
        var monitor = GetMonitor(screenIndex);
        if (monitor is null) return false;

        bool current = GetProfile(monitor)?.IsLocked ?? monitor.IsLocked;
        return SetScreenLock(screenIndex, !current);
    }

    private async Task OnRotationTickAsync()
    {
        if (_disposed || IsTimerPaused || Interlocked.CompareExchange(ref _rotationTickActive, 1, 0) != 0) return;

        try
        {
            DateTime now = DateTime.UtcNow;
            if (Config.GlobalAutoRotateEnabled)
            {
                int mins = Math.Max(1, Config.GlobalAutoRotateMinutes);
                if ((now - _lastGlobalRotateUtc).TotalMinutes >= mins)
                {
                    _lastGlobalRotateUtc = now;
                    await RandomAllAsync();
                    return;
                }
            }

            foreach (var monitor in Monitors.ToList())
            {
                var profile = GetProfile(monitor);
                if (profile is null || profile.IsLocked || !profile.AutoRotateEnabled || profile.Folders.Count == 0)
                {
                    continue;
                }

                int mins = Math.Max(1, profile.AutoRotateMinutes);
                DateTime last = _lastScreenRotateUtc.GetOrAdd(monitor.DevicePath, now);
                if ((now - last).TotalMinutes >= mins)
                {
                    _lastScreenRotateUtc[monitor.DevicePath] = now;
                    await RandomScreenAsync(monitor.Index, "ACTIVE");
                }
            }
        }
        catch
        {
        }
        finally
        {
            Interlocked.Exchange(ref _rotationTickActive, 0);
        }
    }

    public static List<ImageEntry> FilterByOrientation(
        IReadOnlyList<ImageEntry> entries,
        MonitorInfo monitor,
        OrientationFilter filter)
    {
        if (filter == OrientationFilter.All)
        {
            return [.. entries];
        }

        var result = new List<ImageEntry>();
        foreach (var entry in entries)
        {
            if (MatchesOrientation(entry, monitor, filter))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    private static bool MatchesOrientation(ImageEntry entry, MonitorInfo monitor, OrientationFilter filter)
    {
        if (filter == OrientationFilter.All)
        {
            return true;
        }

        OrientationKind target = filter switch
        {
            OrientationFilter.LandscapeOnly => OrientationKind.Landscape,
            OrientationFilter.PortraitOnly => OrientationKind.Portrait,
            OrientationFilter.MatchMonitor => monitor.Orientation,
            _ => monitor.Orientation
        };

        var dims = ImageProcessingService.TryIdentifyDimensionsCached(
            entry.FilePath,
            entry.LastWriteTimeUtc.Ticks,
            entry.FileSize);
        if (dims is null)
        {
            return false;
        }

        var kind = dims.Value.Width > dims.Value.Height
            ? OrientationKind.Landscape
            : dims.Value.Height > dims.Value.Width
                ? OrientationKind.Portrait
                : OrientationKind.Square;

        return kind == target || kind == OrientationKind.Square;
    }

    private static bool IsValidLocalImagePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }

        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsUnc)
        {
            return false;
        }

        return ImageProcessingService.IsSupportedImage(path);
    }

    private static IReadOnlyList<ImageEntry> ExcludeRecent(
        IReadOnlyList<ImageEntry> pool,
        ScreenProfile profile,
        string? currentPath)
    {
        if (pool.Count <= 1) return pool;

        int recentWindow = Math.Min(pool.Count - 1, 10);
        var excluded = new HashSet<string>(
            profile.History.TakeLast(recentWindow),
            StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(currentPath))
        {
            excluded.Add(currentPath);
        }

        var filtered = pool.Where(e => !excluded.Contains(e.FilePath)).ToList();
        if (filtered.Count > 0) return filtered;

        var withoutCurrent = pool.Where(e =>
            !string.Equals(e.FilePath, currentPath, StringComparison.OrdinalIgnoreCase)).ToList();
        return withoutCurrent.Count > 0 ? withoutCurrent : pool;
    }

    private static void PushHistory(ScreenProfile profile, string path)
    {
        if (profile.HistoryCursor >= 0 && profile.HistoryCursor < profile.History.Count - 1)
        {
            profile.History.RemoveRange(profile.HistoryCursor + 1, profile.History.Count - profile.HistoryCursor - 1);
        }

        if (profile.History.Count == 0 ||
            !string.Equals(profile.History[^1], path, StringComparison.OrdinalIgnoreCase))
        {
            profile.History.Add(path);
        }

        const int maxHistory = 50;
        if (profile.History.Count > maxHistory)
        {
            profile.History.RemoveRange(0, profile.History.Count - maxHistory);
        }

        profile.HistoryCursor = profile.History.Count - 1;
    }

    private static List<ImageEntry> Shuffle(List<ImageEntry> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    public void Dispose()
    {
        _disposed = true;
        _rotationTimer.Stop();
        _rotationTimer.Dispose();
        _applyLock.Dispose();
    }
}
