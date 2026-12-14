namespace WallpaperDream.Core.Models;

public sealed class WallpaperFolderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Folder";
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
    public bool IsLocked { get; set; }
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

public sealed class WallpaperScene
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, string> WallpapersByDevice { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public enum ScheduleActionKind
{
    SwitchActiveFolder,
    ApplyScene,
    ToggleSafeMode
}

public sealed class ScheduleRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string TimeOfDay { get; set; } = "07:00";
    public ScheduleActionKind ActionKind { get; set; } = ScheduleActionKind.SwitchActiveFolder;
    public int? TargetScreenIndex { get; set; }
    public string TargetFolderOrScene { get; set; } = string.Empty;
    public bool RollImmediately { get; set; } = true;
}

public sealed class AppConfig
{
    public string Language { get; set; } = "en";
    public string Theme { get; set; } = "Obsidian";
    public string AbyssalArtwork { get; set; } = "Pirate";
    public string? AbyssalCustomImagePath { get; set; }
    public int ApiPort { get; set; } = 8771;
    public bool StartWithWindows { get; set; }
    public bool KeepPickerOpenOnApply { get; set; } = true;
    public bool SafeModePausesTimer { get; set; } = true;
    public bool PauseTimerOnFullscreen { get; set; } = true;
    public bool ScheduleEnabled { get; set; } = true;
    public CursorWarpMode CursorWarpMode { get; set; } = CursorWarpMode.LastPosition;
    public bool CursorPulseEnabled { get; set; } = true;
    public bool GlobalAutoRotateEnabled { get; set; }
    public int GlobalAutoRotateMinutes { get; set; } = 30;
    public int PickerThumbnailSize { get; set; } = 240;
    public PickerSortMode PickerSortMode { get; set; } = PickerSortMode.DateDesc;
    public OrientationFilter PickerOrientationFilter { get; set; } = OrientationFilter.All;
    public int MonitorPreviewHeight { get; set; } = 280;
    public string MonitorPreviewMode { get; set; } = "Cards";
    public string MainWindowStartupMode { get; set; } = "Remember";
    public string MainWindowTargetScreen { get; set; } = "Auto";
    public int? MainWindowLeft { get; set; }
    public int? MainWindowTop { get; set; }
    public int? MainWindowWidth { get; set; }
    public int? MainWindowHeight { get; set; }
    public bool MainWindowMaximized { get; set; }
    public List<string> CursorCycleDevicePaths { get; set; } = [];
    public List<ScreenProfile> Screens { get; set; } = [];
    public List<HotkeyBinding> Hotkeys { get; set; } = [];
    public List<WallpaperScene> Scenes { get; set; } = [];
    public List<ScheduleRule> ScheduleRules { get; set; } = [];
    public List<string> FavoritePaths { get; set; } = [];
    public List<string> BlacklistedPaths { get; set; } = [];
}

public sealed class RuntimeInfo
{
    public int ProcessId { get; set; }
    public int ApiPort { get; set; }
    public int ConfiguredPort { get; set; }
    public bool PortFallbackOccurred { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public string ApiToken { get; set; } = string.Empty;
    public string BaseUrl => $"http://127.0.0.1:{ApiPort}";
}
