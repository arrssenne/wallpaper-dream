using WallpaperDream.Core.Models;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;
using Xunit;

namespace WallpaperDream.Tests;

public sealed class ConfigAndPathsTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WD_Test_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public void AppPaths_CreatesDirectories_AndSavesConfigRoundtrip()
    {
        var paths = new AppPaths(_tempDir);
        Assert.True(Directory.Exists(paths.ThumbnailsDirectory));
        Assert.True(Directory.Exists(paths.RenderedDirectory));

        var cfgService = new ConfigService(paths);
        var cfg = cfgService.Load();
        Assert.Equal(8771, cfg.ApiPort);
        Assert.True(cfg.Hotkeys.Count > 0);

        cfg.ApiPort = 8775;
        cfg.KeepPickerOpenOnApply = false;
        cfg.Screens.Add(new ScreenProfile
        {
            DevicePath = @"\\?\DISPLAY#TEST",
            Alias = "Moniteur Test",
            FitMode = FitMode.Fit,
            Folders =
            [
                new WallpaperFolderConfig { Name = "Jour", Path = _tempDir },
                new WallpaperFolderConfig { Name = "Nuit", Path = _tempDir },
                new WallpaperFolderConfig { Name = "Favoris", Path = _tempDir }
            ]
        });
        cfgService.Save(cfg);

        var reloaded = cfgService.Load();
        Assert.Equal(8775, reloaded.ApiPort);
        Assert.False(reloaded.KeepPickerOpenOnApply);
        Assert.Single(reloaded.Screens);
        Assert.Equal(3, reloaded.Screens[0].Folders.Count);
        Assert.Equal(FitMode.Fit, reloaded.Screens[0].FitMode);
    }

    [Theory]
    [InlineData("ctrl+alt+1", true, "Ctrl+Alt+1")]
    [InlineData("Ctrl+Shift+D1", true, "Ctrl+Shift+1")]
    [InlineData("Ctrl+Alt+D0", true, "Ctrl+Alt+0")]
    [InlineData("Ctrl+Alt+NumPad1", true, "Ctrl+Alt+NumPad1")]
    [InlineData("Ctrl+Alt+Oem102", true, "Ctrl+Alt+Oem102")]
    [InlineData("SHIFT + f5", true, "Shift+F5")]
    [InlineData("win+ctrl+right", true, "Ctrl+Win+Right")]
    [InlineData("invalidkey999", false, "")]
    [InlineData("", false, "")]
    public void HotkeyInterop_ParsesAndNormalizesGestures(string input, bool expectedOk, string expectedNormalized)
    {
        bool ok = HotkeyInterop.TryParseGesture(input, out _, out _, out string normalized);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(expectedNormalized, normalized);
        }
    }

    [Fact]
    public void MonitorPreviewSettings_HaveLargeCardDefaults_AndPersistRoundtrip()
    {
        var paths = new AppPaths(Path.Combine(_tempDir, "preview_cfg"));
        var cfgService = new ConfigService(paths);

        var cfg = cfgService.Load();
        Assert.Equal(280, cfg.MonitorPreviewHeight);
        Assert.Equal("Cards", cfg.MonitorPreviewMode);

        cfg.MonitorPreviewHeight = 380;
        cfg.MonitorPreviewMode = "PhysicalMap";
        cfgService.Save(cfg);

        var reloaded = cfgService.Load();
        Assert.Equal(380, reloaded.MonitorPreviewHeight);
        Assert.Equal("PhysicalMap", reloaded.MonitorPreviewMode);
    }

    [Fact]
    public void ConfigService_EnsureDefaultHotkeys_HandlesDuplicatesAndNullWithoutThrowing()
    {
        var cfg = new AppConfig();
        cfg.Hotkeys.Add(new HotkeyBinding { ActionId = null!, Gesture = "Ctrl+Alt+9" });
        cfg.Hotkeys.Add(new HotkeyBinding { ActionId = "picker.open", Gesture = string.Empty });
        cfg.Hotkeys.Add(new HotkeyBinding { ActionId = "picker.open", Gesture = "Ctrl+Shift+P" });

        ConfigService.EnsureDefaultHotkeys(cfg, 3);

        var pickerBindings = cfg.Hotkeys.Where(h => h.ActionId == "picker.open").ToList();
        Assert.NotEmpty(pickerBindings);
        Assert.Contains(pickerBindings, h => h.Gesture == "Ctrl+Shift+P");
    }

    [Theory]
    [InlineData("A", false)]
    [InlineData("Space", false)]
    [InlineData("Enter", false)]
    [InlineData("Ctrl+A", true)]
    [InlineData("F13", true)]
    [InlineData("Shift+F5", true)]
    [InlineData("Pause", true)]
    public void HotkeyInterop_IsSafeGlobalHotkey_BlocksBareTypingKeys(string gesture, bool expectedSafe)
    {
        bool parsed = HotkeyInterop.TryParseGesture(gesture, out var mods, out uint vk, out _);
        Assert.True(parsed);
        Assert.Equal(expectedSafe, HotkeyInterop.IsSafeGlobalHotkey(mods, vk));
    }

    [Fact]
    public void ConfigService_EnsureDefaultHotkeys_PreservesCustomizedBindingsWhenMonitorShrinks_AndCreatesFolderCHotkeys()
    {
        var cfg = new AppConfig();
        cfg.Screens.Add(new ScreenProfile
        {
            DevicePath = @"\\?\DISPLAY#M1",
            Alias = "M1",
            Folders =
            [
                new WallpaperFolderConfig { Id = "fA", Name = "A", Path = _tempDir },
                new WallpaperFolderConfig { Id = "fB", Name = "B", Path = _tempDir },
                new WallpaperFolderConfig { Id = "fC", Name = "C", Path = _tempDir },
                new WallpaperFolderConfig { Id = "fD", Name = "D", Path = _tempDir }
            ]
        });

        ConfigService.EnsureDefaultHotkeys(cfg, 3);

        Assert.Contains(cfg.Hotkeys, h => h.ActionId == "wallpaper.random.1.C");
        Assert.Contains(cfg.Hotkeys, h => h.ActionId == "wallpaper.random.1.D");

        var mon3Custom = cfg.Hotkeys.First(h => h.ActionId == "wallpaper.random.3.A");
        mon3Custom.Gesture = "Ctrl+Alt+F9";

        // Monitor 3 disconnects -> monitorCount shrinks to 1
        ConfigService.EnsureDefaultHotkeys(cfg, 1);

        var preserved = cfg.Hotkeys.FirstOrDefault(h => h.ActionId == "wallpaper.random.3.A");
        Assert.NotNull(preserved);
        Assert.Equal("Ctrl+Alt+F9", preserved.Gesture);
        Assert.Contains(cfg.Hotkeys, h => h.ActionId == "wallpaper.random.1.C");
    }

    [Fact]
    public void ConfigService_ExportAndImport_CreatesBackup_RemapsMonitors_AndPreservesHotkeys()
    {
        Directory.CreateDirectory(_tempDir);
        var paths = new AppPaths(Path.Combine(_tempDir, "import_export_data"));
        var cfgSvc = new ConfigService(paths);

        var initialCfg = cfgSvc.Load();
        initialCfg.ApiPort = 8772;
        cfgSvc.Save(initialCfg);

        var exportCfg = new AppConfig
        {
            ApiPort = 8779,
            Screens =
            [
                new ScreenProfile
                {
                    DevicePath = @"\\?\DISPLAY#OLD1",
                    Alias = "Old Primary",
                    FitMode = FitMode.Fit,
                    Folders = [new WallpaperFolderConfig { Id = "expA", Name = "ExportA", Path = _tempDir }]
                },
                new ScreenProfile
                {
                    DevicePath = @"\\?\DISPLAY#OLD2",
                    Alias = "Old Secondary",
                    FitMode = FitMode.Fill,
                    Folders = [new WallpaperFolderConfig { Id = "expB", Name = "ExportB", Path = _tempDir }]
                }
            ],
            Hotkeys =
            [
                new HotkeyBinding { ActionId = "picker.open", Gesture = "Ctrl+Alt+P" }
            ]
        };

        string exportPath = Path.Combine(_tempDir, "backup_export.json");
        cfgSvc.ExportToFile(exportCfg, exportPath);
        Assert.True(File.Exists(exportPath));

        var currentMonitors = new List<MonitorInfo>
        {
            new() { Index = 1, DevicePath = @"\\?\DISPLAY#NEW1", Width = 2560, Height = 1440, IsPrimary = true },
            new() { Index = 2, DevicePath = @"\\?\DISPLAY#NEW2", Width = 1920, Height = 1080, IsPrimary = false }
        };

        var imported = cfgSvc.ImportFromFile(exportPath, currentMonitors);

        string[] backups = Directory.GetFiles(paths.DataDirectory, "*.before_import.*.bak", SearchOption.AllDirectories);
        Assert.NotEmpty(backups);

        Assert.Equal(8779, imported.ApiPort);
        Assert.Equal(2, imported.Screens.Count);
        Assert.Equal(@"\\?\DISPLAY#NEW1", imported.Screens[0].DevicePath);
        Assert.Equal(@"\\?\DISPLAY#NEW2", imported.Screens[1].DevicePath);
        Assert.Contains(imported.Screens[0].Folders, f => f.Name == "ExportA");
        Assert.Contains(imported.Hotkeys, h => h.ActionId == "picker.open" && h.Gesture == "Ctrl+Alt+P");
    }

    [Fact]
    public void ThemeSetting_DefaultsToObsidian_AndPersistsLcarsRoundtrip()
    {
        var paths = new AppPaths(Path.Combine(_tempDir, "theme_cfg"));
        var cfgService = new ConfigService(paths);

        var cfg = cfgService.Load();
        Assert.Equal("Obsidian", cfg.Theme);

        cfg.Theme = "Lcars";
        cfgService.Save(cfg);

        var reloaded = cfgService.Load();
        Assert.Equal("Lcars", reloaded.Theme);

        cfg.Theme = "Abyssal";
        cfgService.Save(cfg);

        var reloadedAbyssal = cfgService.Load();
        Assert.Equal("Abyssal", reloadedAbyssal.Theme);
    }

    [Fact]
    public void AbyssalArtworkSetting_DefaultsToPirate_AndPersistsCustomRoundtrip()
    {
        var paths = new AppPaths(Path.Combine(_tempDir, "abyssal_art_cfg"));
        var cfgService = new ConfigService(paths);

        var cfg = cfgService.Load();
        Assert.Equal("Pirate", cfg.AbyssalArtwork);
        Assert.Null(cfg.AbyssalCustomImagePath);

        cfg.AbyssalArtwork = "Seedream";
        cfgService.Save(cfg);
        Assert.Equal("Seedream", cfgService.Load().AbyssalArtwork);

        cfg.AbyssalArtwork = "Tentacles";
        cfgService.Save(cfg);
        Assert.Equal("Tentacles", cfgService.Load().AbyssalArtwork);

        cfg.AbyssalArtwork = "Custom";
        cfg.AbyssalCustomImagePath = @"C:\Temp\my_custom_abyssal.png";
        cfgService.Save(cfg);

        var reloaded = cfgService.Load();
        Assert.Equal("Custom", reloaded.AbyssalArtwork);
        Assert.Equal(@"C:\Temp\my_custom_abyssal.png", reloaded.AbyssalCustomImagePath);
    }

    [Fact]
    public void MainWindowStartupSettings_DefaultAndRoundtripPersist()
    {
        var paths = new AppPaths(Path.Combine(_tempDir, "mainwin_cfg"));
        var cfgService = new ConfigService(paths);

        var cfg = cfgService.Load();
        Assert.Equal("Remember", cfg.MainWindowStartupMode);
        Assert.Equal("Auto", cfg.MainWindowTargetScreen);
        Assert.Null(cfg.MainWindowWidth);
        Assert.Null(cfg.MainWindowHeight);
        Assert.False(cfg.MainWindowMaximized);

        cfg.MainWindowStartupMode = "Custom";
        cfg.MainWindowTargetScreen = @"\\?\DISPLAY#MON3";
        cfg.MainWindowLeft = 2600;
        cfg.MainWindowTop = 80;
        cfg.MainWindowWidth = 1040;
        cfg.MainWindowHeight = 1620;
        cfg.MainWindowMaximized = false;
        cfgService.Save(cfg);

        var reloaded = cfgService.Load();
        Assert.Equal("Custom", reloaded.MainWindowStartupMode);
        Assert.Equal(@"\\?\DISPLAY#MON3", reloaded.MainWindowTargetScreen);
        Assert.Equal(2600, reloaded.MainWindowLeft);
        Assert.Equal(80, reloaded.MainWindowTop);
        Assert.Equal(1040, reloaded.MainWindowWidth);
        Assert.Equal(1620, reloaded.MainWindowHeight);
        Assert.False(reloaded.MainWindowMaximized);
    }

    [Fact]
    public void WindowBoundsCalculator_ComputesTallCustomMaximizedAndClampsDisconnectedMonitor()
    {
        var primary = new WindowBoundsCalculator.PixelRect(0, 0, 2560, 1400);
        var portrait = new WindowBoundsCalculator.PixelRect(2560, -200, 1080, 1880);
        var allAreas = new[] { primary, portrait };

        var tallCfg = new AppConfig { MainWindowStartupMode = "Tall" };
        var tall = WindowBoundsCalculator.ComputePlacement(tallCfg, primary, allAreas);
        Assert.False(tall.Maximize);
        Assert.Equal(1240, tall.Width);
        Assert.Equal(1288, tall.Height);
        Assert.True(tall.Height > tall.Width);

        var customPortraitCfg = new AppConfig
        {
            MainWindowStartupMode = "Custom",
            MainWindowWidth = 1200,
            MainWindowHeight = 1600
        };
        var customOnPortrait = WindowBoundsCalculator.ComputePlacement(customPortraitCfg, portrait, allAreas);
        Assert.Equal(1080, customOnPortrait.Width);
        Assert.Equal(1600, customOnPortrait.Height);
        Assert.Equal(2560, customOnPortrait.Left);

        var maxCfg = new AppConfig { MainWindowStartupMode = "Maximized" };
        var maxPlacement = WindowBoundsCalculator.ComputePlacement(maxCfg, primary, allAreas);
        Assert.True(maxPlacement.Maximize);

        var offScreenCfg = new AppConfig
        {
            MainWindowStartupMode = "Remember",
            MainWindowLeft = -5000,
            MainWindowTop = -5000,
            MainWindowWidth = 1220,
            MainWindowHeight = 1260
        };
        var clamped = WindowBoundsCalculator.ComputePlacement(offScreenCfg, primary, allAreas);
        Assert.InRange(clamped.Left, 0, 2560 - clamped.Width);
        Assert.InRange(clamped.Top, 0, 1400 - clamped.Height);
        Assert.Equal(1220, clamped.Width);
        Assert.Equal(1260, clamped.Height);
    }
}
