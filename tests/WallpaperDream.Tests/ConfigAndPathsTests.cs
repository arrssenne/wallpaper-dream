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
}
