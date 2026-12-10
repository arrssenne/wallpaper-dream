namespace WallpaperDream.Core.Models;

public sealed class WallpaperFolderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Dossier";
    public string Path { get; set; } = string.Empty;
    public bool IncludeSubdirectories { get; set; }
}

public sealed class ScreenProfile
{
    public string DevicePath { get; set; } = string.Empty;
    public string GdiName { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public FitMode FitMode { get; set; } = FitMode.Fill;
    public bool AmbientBlurFill { get; set; }
    public string BackgroundHex { get; set; } = "#0D0B14";
    public OrientationFilter OrientationFilter { get; set; } = OrientationFilter.All;
    public string? ActiveFolderId { get; set; }
    public List<WallpaperFolderConfig> Folders { get; set; } = [];
    public bool AutoRotateEnabled { get; set; }
    public int AutoRotateMinutes { get; set; } = 30;
    public string? SafeWallpaperPath { get; set; }
    public string? LastWallpaperPath { get; set; }
    public List<string> History { get; set; } = [];
    public int HistoryCursor { get; set; } = -1;
}

public sealed class HotkeyBinding
{
    public string ActionId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Gesture { get; set; } = string.Empty;
}

public sealed class AppConfig
{
    public string Language { get; set; } = "en";
    public int ApiPort { get; set; } = 8771;
    public bool StartWithWindows { get; set; }
    public bool KeepPickerOpenOnApply { get; set; } = true;
    public bool SafeModePausesTimer { get; set; } = true;
    public CursorWarpMode CursorWarpMode { get; set; } = CursorWarpMode.LastPosition;
    public bool CursorPulseEnabled { get; set; } = true;
    public bool GlobalAutoRotateEnabled { get; set; }
    public int GlobalAutoRotateMinutes { get; set; } = 30;
    public int PickerThumbnailSize { get; set; } = 240;
    public PickerSortMode PickerSortMode { get; set; } = PickerSortMode.DateDesc;
    public List<string> CursorCycleDevicePaths { get; set; } = [];
    public List<ScreenProfile> Screens { get; set; } = [];
    public List<HotkeyBinding> Hotkeys { get; set; } = [];
}

public sealed class RuntimeInfo
{
    public int ProcessId { get; set; }
    public int ApiPort { get; set; }
    public int ConfiguredPort { get; set; }
    public bool PortFallbackOccurred { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public string BaseUrl => $"http://127.0.0.1:{ApiPort}";
}
