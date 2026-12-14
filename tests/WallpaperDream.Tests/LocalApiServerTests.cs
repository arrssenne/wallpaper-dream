using System.Net;
using System.Net.Http;
using System.Text;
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

    private sealed class ApiTestHarness : IDisposable
    {
        public AppPaths Paths { get; }
        public ConfigService ConfigService { get; }
        public ImageProcessingService ImageService { get; }
        public FolderWatcherService Watcher { get; }
        public FakeDesktopWallpaperBackend Backend { get; }
        public WallpaperService WallpaperService { get; }
        public CursorWarpService CursorService { get; }
        public LocalApiServer Api { get; }

        public ApiTestHarness(string rootDir)
        {
            Paths = new AppPaths(Path.Combine(rootDir, "data"));
            ConfigService = new ConfigService(Paths);
            ImageService = new ImageProcessingService(Paths);
            Watcher = new FolderWatcherService(ImageService);
            Backend = new FakeDesktopWallpaperBackend();
            WallpaperService = new WallpaperService(Backend, ConfigService, ImageService, Watcher);
            CursorService = new CursorWarpService(WallpaperService);
            Api = new LocalApiServer(WallpaperService, CursorService, ConfigService);
        }

        public void Dispose()
        {
            Api.Dispose();
            WallpaperService.Dispose();
            Watcher.Dispose();
        }
    }

    [Fact]
    public async Task ApiServer_HandlesFallbackPort_Status_Random_Prev_Next_Scenes_Picker_AndTimer()
    {
        string folder = Path.Combine(_tempDir, "Wallpapers");
        Directory.CreateDirectory(folder);
        for (int i = 1; i <= 2; i++)
        {
            using var img = new Image<Rgba32>(800, 600, new Rgba32((byte)(i * 60), 92, 246));
            await img.SaveAsPngAsync(Path.Combine(folder, $"wp{i}.png"));
        }

        using var h = new ApiTestHarness(_tempDir);
        var wpSvc = h.WallpaperService;
        var paths = h.Paths;
        var api = h.Api;

        wpSvc.GetProfile(1)!.Folders.Add(new WallpaperFolderConfig { Id = "f1", Name = "Base", Path = folder });
        wpSvc.SaveConfig();

        // Occupy base port to test automatic fallback
        int basePort = 18771;
        using var blocker = new HttpListener();
        blocker.Prefixes.Add($"http://127.0.0.1:{basePort}/");
        blocker.Start();

        int? pickerScreenRequested = null;
        api.OpenPickerRequested += s => pickerScreenRequested = s;

        var rt = api.Start(basePort);
        Assert.True(rt.PortFallbackOccurred);
        Assert.True(rt.ApiPort > basePort);
        Assert.False(string.IsNullOrWhiteSpace(rt.ApiToken));
        Assert.True(File.Exists(paths.RuntimePath));

        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add(LocalApiServer.TokenHeaderName, rt.ApiToken);

        string statusJson = await client.GetStringAsync($"{rt.BaseUrl}/api/status");
        using var statusDoc = JsonDocument.Parse(statusJson);
        Assert.True(statusDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(3, statusDoc.RootElement.GetProperty("monitors").GetArrayLength());
        Assert.False(statusDoc.RootElement.GetProperty("monitors")[0].GetProperty("isLocked").GetBoolean());
        var runtimeEl = statusDoc.RootElement.GetProperty("runtime");
        Assert.False(runtimeEl.TryGetProperty("apiToken", out _));

        var lockResp = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/lock/1", new StringContent(string.Empty));
        Assert.True(lockResp.IsSuccessStatusCode);
        Assert.True(wpSvc.GetMonitor(1)!.IsLocked);

        var lockOffResp = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/lock/1?locked=false", new StringContent(string.Empty));
        Assert.True(lockOffResp.IsSuccessStatusCode);
        Assert.False(wpSvc.GetMonitor(1)!.IsLocked);

        var r1 = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/random/1?folder=A", new StringContent(string.Empty));
        Assert.True(r1.IsSuccessStatusCode);
        string? firstWp = wpSvc.GetMonitor(1)!.CurrentWallpaperPath;

        var r2 = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/random/1?folder=A", new StringContent(string.Empty));
        Assert.True(r2.IsSuccessStatusCode);
        string? secondWp = wpSvc.GetMonitor(1)!.CurrentWallpaperPath;
        Assert.NotEqual(firstWp, secondWp);

        var prev = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/prev/1", new StringContent(string.Empty));
        Assert.True(prev.IsSuccessStatusCode);
        Assert.Equal(firstWp, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);

        var next = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/next/1", new StringContent(string.Empty));
        Assert.True(next.IsSuccessStatusCode);
        Assert.Equal(secondWp, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);

        var saveScene = await client.PostAsync($"{rt.BaseUrl}/api/scenes/save?name=Smoke", new StringContent(string.Empty));
        Assert.True(saveScene.IsSuccessStatusCode);

        string scenesJson = await client.GetStringAsync($"{rt.BaseUrl}/api/scenes");
        using var scenesDoc = JsonDocument.Parse(scenesJson);
        Assert.True(scenesDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains(scenesDoc.RootElement.GetProperty("scenes").EnumerateArray(),
            s => string.Equals(s.GetProperty("name").GetString(), "Smoke", StringComparison.Ordinal));

        var r3 = await client.PostAsync($"{rt.BaseUrl}/api/wallpaper/random/1?folder=A", new StringContent(string.Empty));
        Assert.True(r3.IsSuccessStatusCode);
        Assert.Equal(firstWp, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);

        var applyScene = await client.PostAsync($"{rt.BaseUrl}/api/scenes/apply/Smoke", new StringContent(string.Empty));
        Assert.True(applyScene.IsSuccessStatusCode);
        Assert.Equal(secondWp, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);

        var identify = await client.PostAsync($"{rt.BaseUrl}/api/ui/identify", new StringContent(string.Empty));
        Assert.True(identify.IsSuccessStatusCode);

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

    [Fact]
    public async Task ApiServer_EnforcesToken_StrictHost_AndHardensApplyEndpoint()
    {
        using var h = new ApiTestHarness(Path.Combine(_tempDir, "sec"));
        var rt = h.Api.Start(18871);

        using var noTokenClient = new HttpClient();
        var noTokenResp = await noTokenClient.GetAsync($"{rt.BaseUrl}/api/status");
        Assert.Equal(HttpStatusCode.Unauthorized, noTokenResp.StatusCode);

        using var wrongTokenClient = new HttpClient();
        wrongTokenClient.DefaultRequestHeaders.Add(LocalApiServer.TokenHeaderName, "wrong-token");
        var wrongTokenResp = await wrongTokenClient.GetAsync($"{rt.BaseUrl}/api/status");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongTokenResp.StatusCode);

        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add(LocalApiServer.TokenHeaderName, rt.ApiToken);

        using var badHostReq = new HttpRequestMessage(HttpMethod.Get, $"{rt.BaseUrl}/api/status");
        badHostReq.Headers.Host = "evil.example:18771";
        var badHostResp = await client.SendAsync(badHostReq);
        Assert.Equal(HttpStatusCode.Forbidden, badHostResp.StatusCode);

        var badJsonResp = await client.PostAsync(
            $"{rt.BaseUrl}/api/wallpaper/apply",
            new StringContent("{bad", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, badJsonResp.StatusCode);

        var uncJson = JsonSerializer.Serialize(new { screen = 1, path = @"\\server\share\pic.png" });
        var uncResp = await client.PostAsync(
            $"{rt.BaseUrl}/api/wallpaper/apply",
            new StringContent(uncJson, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, uncResp.StatusCode);

        string exePath = Path.Combine(_tempDir, "bad.exe");
        Directory.CreateDirectory(_tempDir);
        await File.WriteAllBytesAsync(exePath, [0x4D, 0x5A]);
        var exeJson = JsonSerializer.Serialize(new { screen = 1, path = exePath });
        var exeResp = await client.PostAsync(
            $"{rt.BaseUrl}/api/wallpaper/apply",
            new StringContent(exeJson, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, exeResp.StatusCode);

        h.Api.Stop();
    }

    [Fact]
    public async Task ApiServer_V130_StatusFields_ApplyAll_AndSpan_WithPathHardening()
    {
        Directory.CreateDirectory(_tempDir);
        string wpPath = Path.Combine(_tempDir, "apply_all_api.png");
        using (var img = new Image<Rgba32>(2560, 1440, new Rgba32(139, 92, 246)))
        {
            await img.SaveAsPngAsync(wpPath);
        }

        string spanPath = Path.Combine(_tempDir, "pano_span_api.png");
        using (var img = new Image<Rgba32>(3840, 2160, new Rgba32(16, 185, 129)))
        {
            await img.SaveAsPngAsync(spanPath);
        }

        string blockedPath = Path.Combine(_tempDir, "blocked.png");
        using (var img = new Image<Rgba32>(800, 600, new Rgba32(16, 185, 129)))
        {
            await img.SaveAsPngAsync(blockedPath);
        }

        using var h = new ApiTestHarness(Path.Combine(_tempDir, "v130"));
        var wpSvc = h.WallpaperService;
        wpSvc.ToggleFavorite(wpPath);
        wpSvc.AddToBlacklist(blockedPath);
        wpSvc.Config.ScheduleEnabled = true;
        wpSvc.SaveConfig();

        var rt = h.Api.Start(18971);
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add(LocalApiServer.TokenHeaderName, rt.ApiToken);

        string statusJson = await client.GetStringAsync($"{rt.BaseUrl}/api/status");
        using var statusDoc = JsonDocument.Parse(statusJson);
        Assert.False(statusDoc.RootElement.GetProperty("autoPausedByFullscreen").GetBoolean());
        Assert.True(statusDoc.RootElement.GetProperty("scheduleEnabled").GetBoolean());
        Assert.Equal(1, statusDoc.RootElement.GetProperty("favoritesCount").GetInt32());
        Assert.Equal(1, statusDoc.RootElement.GetProperty("blacklistCount").GetInt32());

        // Lock monitor 2 so apply-all skips it
        wpSvc.ToggleScreenLock(2);
        var applyAllResp = await client.PostAsync(
            $"{rt.BaseUrl}/api/wallpaper/apply-all",
            new StringContent(JsonSerializer.Serialize(new { path = wpPath }), Encoding.UTF8, "application/json"));
        Assert.True(applyAllResp.IsSuccessStatusCode);
        Assert.Equal(wpPath, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.Null(wpSvc.GetMonitor(2)!.CurrentWallpaperPath);
        Assert.Equal(wpPath, wpSvc.GetMonitor(3)!.CurrentWallpaperPath);

        // Unlock monitor 2 and span across all monitors
        wpSvc.ToggleScreenLock(2);
        var spanResp = await client.PostAsync(
            $"{rt.BaseUrl}/api/wallpaper/span",
            new StringContent(JsonSerializer.Serialize(new { path = spanPath }), Encoding.UTF8, "application/json"));
        Assert.True(spanResp.IsSuccessStatusCode);
        Assert.NotNull(wpSvc.GetMonitor(1)!.CurrentWallpaperPath);
        Assert.NotNull(wpSvc.GetMonitor(2)!.CurrentWallpaperPath);
        Assert.NotNull(wpSvc.GetMonitor(3)!.CurrentWallpaperPath);
        Assert.NotEqual(wpPath, wpSvc.GetMonitor(1)!.CurrentWallpaperPath);

        // Reject UNC and .exe on both apply-all and span
        string exePath = Path.Combine(_tempDir, "evil.exe");
        await File.WriteAllBytesAsync(exePath, [0x4D, 0x5A]);

        foreach (string endpoint in new[] { "/api/wallpaper/apply-all", "/api/wallpaper/span" })
        {
            var uncResp = await client.PostAsync(
                $"{rt.BaseUrl}{endpoint}",
                new StringContent(JsonSerializer.Serialize(new { path = @"\\server\share\x.png" }), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, uncResp.StatusCode);

            var exeResp = await client.PostAsync(
                $"{rt.BaseUrl}{endpoint}",
                new StringContent(JsonSerializer.Serialize(new { path = exePath }), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, exeResp.StatusCode);
        }

        h.Api.Stop();
    }
}
