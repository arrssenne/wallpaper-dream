using System.Text.Json;
using System.Text.Json.Serialization;
using WallpaperDream.Core.Models;

namespace WallpaperDream.Core.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppPaths _paths;
    private readonly object _sync = new();

    public bool LastLoadHadIoError { get; private set; }

    public ConfigService(AppPaths paths)
    {
        _paths = paths;
    }

    public AppConfig Load()
    {
        lock (_sync)
        {
            LastLoadHadIoError = false;

            if (!File.Exists(_paths.ConfigPath))
            {
                var fresh = new AppConfig();
                EnsureDefaultHotkeys(fresh, 3);
                SaveInternal(fresh);
                return fresh;
            }

            try
            {
                string json = ReadAllTextWithRetry(_paths.ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
                NormalizeConfig(cfg);
                EnsureDefaultHotkeys(cfg, Math.Max(3, cfg.Screens.Count));
                return cfg;
            }
            catch (JsonException)
            {
                var backup = _paths.ConfigPath + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmss");
                try { File.Copy(_paths.ConfigPath, backup, true); } catch { }
                var fresh = new AppConfig();
                EnsureDefaultHotkeys(fresh, 3);
                return fresh;
            }
            catch (IOException)
            {
                // Transient read lock persisted after retries: keep the user's file untouched.
                LastLoadHadIoError = true;
                var fresh = new AppConfig();
                EnsureDefaultHotkeys(fresh, 3);
                return fresh;
            }
        }
    }

    public void Save(AppConfig config, bool forceOverwrite = false)
    {
        lock (_sync)
        {
            if (LastLoadHadIoError && !forceOverwrite)
            {
                return;
            }
            SaveInternal(config);
            LastLoadHadIoError = false;
        }
    }

    public void ExportToFile(AppConfig config, string destinationPath)
    {
        lock (_sync)
        {
            string? dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = JsonSerializer.Serialize(config, JsonOptions);
            WriteJsonAtomic(destinationPath, json);
        }
    }

    public AppConfig ImportFromFile(string sourcePath, IReadOnlyList<MonitorInfo> currentMonitors)
    {
        string json = ReadAllTextWithRetry(sourcePath);
        var imported = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
            ?? throw new InvalidOperationException("Imported configuration is empty or invalid.");

        lock (_sync)
        {
            if (File.Exists(_paths.ConfigPath))
            {
                _paths.EnsureDirectories();
                string backupPath = Path.Combine(
                    _paths.DataDirectory,
                    $"config.before_import.{DateTime.Now:yyyyMMdd_HHmmss}.bak");
                File.Copy(_paths.ConfigPath, backupPath, overwrite: true);
            }

            NormalizeConfig(imported);
            RemapImportedScreens(imported, currentMonitors);
            EnsureDefaultHotkeys(imported, Math.Max(1, currentMonitors.Count));

            LastLoadHadIoError = false;
            Save(imported, forceOverwrite: true);
            return imported;
        }
    }

    private static void NormalizeConfig(AppConfig cfg)
    {
        if (cfg.ApiPort is < 1024 or > 65535)
        {
            cfg.ApiPort = 8771;
        }
        if (cfg.GlobalAutoRotateMinutes < 1) cfg.GlobalAutoRotateMinutes = 30;
        if (cfg.PickerThumbnailSize < 96) cfg.PickerThumbnailSize = 180;

        cfg.Screens ??= [];
        foreach (var screen in cfg.Screens)
        {
            if (screen.AutoRotateMinutes < 1) screen.AutoRotateMinutes = 30;
            screen.Folders ??= [];
            screen.History ??= [];
        }

        cfg.Scenes ??= [];
        foreach (var scene in cfg.Scenes)
        {
            if (scene.WallpapersByDevice is null)
            {
                scene.WallpapersByDevice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
            else if (!Equals(scene.WallpapersByDevice.Comparer, StringComparer.OrdinalIgnoreCase))
            {
                var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in scene.WallpapersByDevice)
                {
                    normalized[kvp.Key] = kvp.Value;
                }
                scene.WallpapersByDevice = normalized;
            }
        }

        cfg.ScheduleRules ??= [];
        cfg.FavoritePaths ??= [];
        cfg.BlacklistedPaths ??= [];
        cfg.Hotkeys ??= [];
    }

    private static void RemapImportedScreens(AppConfig imported, IReadOnlyList<MonitorInfo> currentMonitors)
    {
        if (currentMonitors.Count == 0 || imported.Screens.Count == 0)
        {
            return;
        }

        var matchedForMonitor = new ScreenProfile?[currentMonitors.Count];
        var usedScreenIndices = new HashSet<int>();

        // 1. Match by DevicePath
        for (int mi = 0; mi < currentMonitors.Count; mi++)
        {
            string devPath = currentMonitors[mi].DevicePath;
            if (string.IsNullOrWhiteSpace(devPath)) continue;

            for (int si = 0; si < imported.Screens.Count; si++)
            {
                if (usedScreenIndices.Contains(si)) continue;
                var s = imported.Screens[si];
                if (!string.IsNullOrWhiteSpace(s.DevicePath) &&
                    string.Equals(s.DevicePath, devPath, StringComparison.OrdinalIgnoreCase))
                {
                    matchedForMonitor[mi] = s;
                    usedScreenIndices.Add(si);
                    break;
                }
            }
        }

        // 2. Match by GdiName
        for (int mi = 0; mi < currentMonitors.Count; mi++)
        {
            if (matchedForMonitor[mi] is not null) continue;
            string gdiName = currentMonitors[mi].GdiName;
            if (string.IsNullOrWhiteSpace(gdiName)) continue;

            for (int si = 0; si < imported.Screens.Count; si++)
            {
                if (usedScreenIndices.Contains(si)) continue;
                var s = imported.Screens[si];
                if (!string.IsNullOrWhiteSpace(s.GdiName) &&
                    string.Equals(s.GdiName, gdiName, StringComparison.OrdinalIgnoreCase))
                {
                    matchedForMonitor[mi] = s;
                    usedScreenIndices.Add(si);
                    break;
                }
            }
        }

        // 3. Match by orientation among unused screens
        for (int mi = 0; mi < currentMonitors.Count; mi++)
        {
            if (matchedForMonitor[mi] is not null) continue;
            string monitorOrient = currentMonitors[mi].Orientation.ToString();

            for (int si = 0; si < imported.Screens.Count; si++)
            {
                if (usedScreenIndices.Contains(si)) continue;
                var s = imported.Screens[si];
                if (s.OrientationFilter != OrientationFilter.All &&
                    string.Equals(s.OrientationFilter.ToString(), monitorOrient, StringComparison.OrdinalIgnoreCase))
                {
                    matchedForMonitor[mi] = s;
                    usedScreenIndices.Add(si);
                    break;
                }
            }
        }

        // 4. Match by index order among remaining unused screens
        for (int mi = 0; mi < currentMonitors.Count; mi++)
        {
            if (matchedForMonitor[mi] is not null) continue;

            if (mi < imported.Screens.Count && !usedScreenIndices.Contains(mi))
            {
                matchedForMonitor[mi] = imported.Screens[mi];
                usedScreenIndices.Add(mi);
                continue;
            }

            for (int si = 0; si < imported.Screens.Count; si++)
            {
                if (!usedScreenIndices.Contains(si))
                {
                    matchedForMonitor[mi] = imported.Screens[si];
                    usedScreenIndices.Add(si);
                    break;
                }
            }
        }

        var remapped = new List<ScreenProfile>(Math.Max(currentMonitors.Count, imported.Screens.Count));
        for (int mi = 0; mi < currentMonitors.Count; mi++)
        {
            var matched = matchedForMonitor[mi];
            if (matched is not null)
            {
                matched.DevicePath = currentMonitors[mi].DevicePath;
                matched.GdiName = currentMonitors[mi].GdiName;
                remapped.Add(matched);
            }
        }

        for (int si = 0; si < imported.Screens.Count; si++)
        {
            if (!usedScreenIndices.Contains(si))
            {
                remapped.Add(imported.Screens[si]);
            }
        }

        imported.Screens = remapped;
    }

    private void SaveInternal(AppConfig config)
    {
        string json = JsonSerializer.Serialize(config, JsonOptions);
        WriteJsonAtomic(_paths.ConfigPath, json);
    }

    public void WriteRuntimeInfo(RuntimeInfo info)
    {
        lock (_sync)
        {
            string json = JsonSerializer.Serialize(info, JsonOptions);
            WriteJsonAtomic(_paths.RuntimePath, json);
        }
    }

    private static string ReadAllTextWithRetry(string path)
    {
        int[] delaysMs = [40, 80, 120];
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < delaysMs.Length)
            {
                Thread.Sleep(delaysMs[attempt]);
            }
        }
    }

    private void WriteJsonAtomic(string targetPath, string json)
    {
        _paths.EnsureDirectories();
        string tmp = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, json);
            int[] delaysMs = [40, 60, 80, 100];
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, targetPath, overwrite: true);
                    return;
                }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < delaysMs.Length)
                {
                    Thread.Sleep(delaysMs[attempt]);
                }
            }
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                {
                    File.Delete(tmp);
                }
            }
            catch
            {
            }
        }
    }

    public void DeleteRuntimeInfo()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(_paths.RuntimePath))
                {
                    File.Delete(_paths.RuntimePath);
                }
            }
            catch
            {
            }
        }
    }

    public static void EnsureDefaultHotkeys(AppConfig config, int monitorCount)
    {
        config.Hotkeys ??= [];
        var required = new List<(string ActionId, string Label)>
        {
            ("picker.open", Loc.T("Open Quick Picker", "Ouvrir le Sélecteur Visuel")),
            ("wallpaper.random.all", Loc.T("Global Random (all screens)", "Aléatoire Global (tous les écrans)")),
            ("wallpaper.safe", Loc.T("SFW Mode: Toggle base wallpapers (all screens)", "Mode SFW : Bascule fonds de base (tous les écrans)")),
            ("timer.toggle", Loc.T("Pause / Resume Timer", "Pause / Reprendre la minuterie")),
            ("cursor.next", Loc.T("Cursor: Next screen (1→2→3)", "Curseur : Écran suivant (1→2→3)")),
            ("cursor.prev", Loc.T("Cursor: Previous screen (3→2→1)", "Curseur : Écran précédent (3→2→1)"))
        };

        int maxScreens = Math.Max(Math.Max(1, monitorCount), config.Screens?.Count ?? 0);
        for (int i = 1; i <= maxScreens; i++)
        {
            required.Add(($"wallpaper.random.{i}", Loc.T($"Screen {i}: Random (active folder)", $"Écran {i} : Aléatoire (dossier actif)")));
            required.Add(($"wallpaper.random.{i}.A", Loc.T($"Screen {i}: Random Folder A", $"Écran {i} : Aléatoire Dossier A")));
            required.Add(($"wallpaper.random.{i}.B", Loc.T($"Screen {i}: Random Folder B", $"Écran {i} : Aléatoire Dossier B")));
            if (config.Screens is not null && i - 1 < config.Screens.Count)
            {
                var screen = config.Screens[i - 1];
                if (screen?.Folders is not null && screen.Folders.Count > 2)
                {
                    for (int f = 2; f < screen.Folders.Count; f++)
                    {
                        var folder = screen.Folders[f];
                        if (folder is null) continue;
                        string slot = f < 26 ? ((char)('A' + f)).ToString() : (f + 1).ToString();
                        required.Add((
                            $"wallpaper.random.{i}.{slot}",
                            Loc.T($"Screen {i}: Random Folder {slot} ({folder.Name})", $"Écran {i} : Aléatoire Dossier {slot} ({folder.Name})")
                        ));
                    }
                }
            }
            required.Add(($"wallpaper.next.{i}", Loc.T($"Screen {i}: Next wallpaper", $"Écran {i} : Fond suivant")));
            required.Add(($"wallpaper.prev.{i}", Loc.T($"Screen {i}: Previous wallpaper", $"Écran {i} : Fond précédent")));
            required.Add(($"wallpaper.lock.{i}", Loc.T($"Screen {i}: Lock / Unlock", $"Écran {i} : Verrouiller / Déverrouiller")));
            required.Add(($"cursor.screen.{i}", Loc.T($"Cursor: Go to Screen {i}", $"Curseur : Aller à l'Écran {i}")));
        }

        var seenScenes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in config.Scenes ??= [])
        {
            if (scene is not null &&
                !string.IsNullOrWhiteSpace(scene.Id) &&
                !string.IsNullOrWhiteSpace(scene.Name) &&
                seenScenes.Add(scene.Id))
            {
                required.Add(($"scene.apply.{scene.Id}", Loc.T($"Scene: {scene.Name}", $"Scène : {scene.Name}")));
            }
        }

        var existing = new Dictionary<string, HotkeyBinding>(StringComparer.OrdinalIgnoreCase);
        foreach (var binding in config.Hotkeys)
        {
            if (binding is null || string.IsNullOrWhiteSpace(binding.ActionId))
            {
                continue;
            }
            if (!existing.TryGetValue(binding.ActionId, out var prev) ||
                (string.IsNullOrWhiteSpace(prev.Gesture) && !string.IsNullOrWhiteSpace(binding.Gesture)))
            {
                existing[binding.ActionId] = binding;
            }
        }
        var ordered = new List<HotkeyBinding>(required.Count);
        var addedActionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (actionId, label) in required)
        {
            if (!addedActionIds.Add(actionId))
            {
                continue;
            }
            if (existing.TryGetValue(actionId, out var binding))
            {
                binding.Label = label;
                ordered.Add(binding);
            }
            else
            {
                ordered.Add(new HotkeyBinding
                {
                    ActionId = actionId,
                    Label = label,
                    Gesture = string.Empty
                });
            }
        }

        // Preserve any customized hotkey binding not currently in required (e.g. disconnected monitor or folder).
        foreach (var binding in config.Hotkeys)
        {
            if (binding is null || string.IsNullOrWhiteSpace(binding.ActionId))
            {
                continue;
            }
            if (!addedActionIds.Contains(binding.ActionId) &&
                existing.TryGetValue(binding.ActionId, out var kept) &&
                !string.IsNullOrWhiteSpace(kept.Gesture) &&
                addedActionIds.Add(kept.ActionId))
            {
                ordered.Add(kept);
            }
        }

        config.Hotkeys = ordered;
    }
}
