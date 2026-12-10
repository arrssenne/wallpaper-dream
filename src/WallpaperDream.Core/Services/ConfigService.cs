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

    public ConfigService(AppPaths paths)
    {
        _paths = paths;
    }

    public AppConfig Load()
    {
        lock (_sync)
        {
            if (!File.Exists(_paths.ConfigPath))
            {
                var fresh = new AppConfig();
                EnsureDefaultHotkeys(fresh, 3);
                SaveInternal(fresh);
                return fresh;
            }

            try
            {
                string json = File.ReadAllText(_paths.ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
                if (cfg.ApiPort is < 1024 or > 65535)
                {
                    cfg.ApiPort = 8771;
                }
                if (cfg.GlobalAutoRotateMinutes < 1) cfg.GlobalAutoRotateMinutes = 30;
                if (cfg.PickerThumbnailSize < 96) cfg.PickerThumbnailSize = 180;
                foreach (var screen in cfg.Screens)
                {
                    if (screen.AutoRotateMinutes < 1) screen.AutoRotateMinutes = 30;
                    screen.Folders ??= [];
                    screen.History ??= [];
                }
                EnsureDefaultHotkeys(cfg, Math.Max(3, cfg.Screens.Count));
                return cfg;
            }
            catch
            {
                var backup = _paths.ConfigPath + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmss");
                try { File.Copy(_paths.ConfigPath, backup, true); } catch { }
                var fresh = new AppConfig();
                EnsureDefaultHotkeys(fresh, 3);
                return fresh;
            }
        }
    }

    public void Save(AppConfig config)
    {
        lock (_sync)
        {
            SaveInternal(config);
        }
    }

    private void SaveInternal(AppConfig config)
    {
        _paths.EnsureDirectories();
        string tmp = _paths.ConfigPath + ".tmp";
        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tmp, json);
        File.Move(tmp, _paths.ConfigPath, overwrite: true);
    }

    public void WriteRuntimeInfo(RuntimeInfo info)
    {
        lock (_sync)
        {
            _paths.EnsureDirectories();
            string tmp = _paths.RuntimePath + ".tmp";
            string json = JsonSerializer.Serialize(info, JsonOptions);
            File.WriteAllText(tmp, json);
            File.Move(tmp, _paths.RuntimePath, overwrite: true);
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

        int count = Math.Max(1, monitorCount);
        for (int i = 1; i <= count; i++)
        {
            required.Add(($"wallpaper.random.{i}", Loc.T($"Screen {i}: Random (active folder)", $"Écran {i} : Aléatoire (dossier actif)")));
            required.Add(($"wallpaper.random.{i}.A", Loc.T($"Screen {i}: Random Folder A", $"Écran {i} : Aléatoire Dossier A")));
            required.Add(($"wallpaper.random.{i}.B", Loc.T($"Screen {i}: Random Folder B", $"Écran {i} : Aléatoire Dossier B")));
            required.Add(($"wallpaper.prev.{i}", Loc.T($"Screen {i}: Previous wallpaper", $"Écran {i} : Fond précédent")));
            required.Add(($"cursor.screen.{i}", Loc.T($"Cursor: Go to Screen {i}", $"Curseur : Aller à l'Écran {i}")));
        }

        var existing = config.Hotkeys.ToDictionary(h => h.ActionId, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<HotkeyBinding>(required.Count);
        foreach (var (actionId, label) in required)
        {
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
        config.Hotkeys = ordered;
    }
}
