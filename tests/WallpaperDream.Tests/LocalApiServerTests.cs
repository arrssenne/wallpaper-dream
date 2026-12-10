using System.Net;
using System.Net.Http;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Services;
using Xunit;

namespace WallpaperDream.Tests;

public sealed class LocalApiServerTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WD_ApiTest_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public async Task ApiServer_HandlesFallbackPort_Status_Random_Prev_Picker_AndTimer()
    {
        string folder = Path.Combine(_tempDir, "Wallpapers");
        Directory.CreateDirectory(folder);
        for (int i = 1; i <= 2; i++)
        {
            using var img = new Image<Rgba32>(800, 600, new Rgba32((byte)(i * 60), 92, 246));
            await img.SaveAsPngAsync(Path.Combine(folder, $"wp{i}.png"));
        }

        var paths = new AppPaths(Path.Combine(_tempDir, "data"));
        var cfgSvc = new ConfigService(paths);
        var imgSvc = new ImageProcessingService(paths);
        using var watcher = new FolderWatcherService(imgSvc);
        var backend = new FakeDesktopWallpaperBackend();
        using var wpSvc = new WallpaperService(backend, cfgSvc, imgSvc, watcher);
        var cursorSvc = new CursorWarpService(wpSvc);

        wpSvc.GetProfile(1)!.Folders.Add(new WallpaperFolderConfig { Id = "f1", Name = "Base", Path = folder });
        wpSvc.SaveConfig();

        // Occupy base port to test automatic fallback
        int basePort = 18771;
        using var blocker = new HttpListener();
        blocker.Prefixes.Add($"http://127.0.0.1:{basePort}/");
        blocker.Start();

        using var api = new LocalApiServer(wpSvc, cursorSvc, cfgSvc);
        int? pickerScreenRequested = null;
        api.OpenPickerRequested += s => pickerScreenRequested = s;

        var rt = api.Start(basePort);
        Assert.True(rt.PortFallbackOccurred);
        Assert.True(rt.ApiPort > basePort);
        Assert.True(File.Exists(paths.RuntimePath));

        using var client = new HttpClient();
        string statusJson = await client.GetStringAsync($"{rt.BaseUrl}/api/status");
        using var statusDoc = JsonDocument.Parse(statusJson);
        Assert.True(statusDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(3, statusDoc.RootElement.GetProperty("monitors").GetArrayLength());

        var r1 = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/random/1?folder=A", new StringContent(string.Empty));
        Assert.True(r1.IsSuccessStatusCode);

        var r2 = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/random/1?folder=A", new StringContent(string.Empty));
        Assert.True(r2.IsSuccessStatusCode);

        var prev = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/prev/1", new StringContent(string.Empty));
        Assert.True(prev.IsSuccessStatusCode);

        var picker = await client.PostAsync($"{rt.BaseUrl}/api/ui/picker?screen=2", new StringContent(string.Empty));
        Assert.True(picker.IsSuccessStatusCode);
        Assert.Equal(2, pickerScreenRequested);

        var toggle = await client.PostAsync($"{rt.BaseUrl}/api/timer/toggle", new StringContent(string.Empty));
        Assert.True(toggle.IsSuccessStatusCode);
        Assert.True(wpSvc.IsTimerPaused);

        string sfwImg = Path.Combine(folder, "wp1.png");
        string? beforeSafe = wpSvc.GetMonitor(1)!.CurrentWallpaperPath;
        wpSvc.GetProfile(1)!.SafeWallpaperPath = sfwImg;
        wpSvc.SaveConfig();

        var safeResp = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/safe", new StringContent(string.Empty));
        Assert.True(safeResp.IsSuccessStatusCode);
        Assert.True(wpSvc.IsSafeModeActive);
        Assert.Equal(sfwImg, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);

        var safeExitResp = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/safe", new StringContent(string.Empty));
        Assert.True(safeExitResp.IsSuccessStatusCode);
        Assert.False(wpSvc.IsSafeModeActive);
        Assert.Equal(beforeSafe, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);

        api.Stop();
        Assert.False(File.Exists(paths.RuntimePath));
    }
}
