using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WallpaperDream.Core.Models;

namespace WallpaperDream.Core.Services;

public sealed class LocalApiServer : IDisposable
{
    public const string TokenHeaderName = "X-WallpaperDream-Token";
    private const int MaxBodyBytes = 32 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed record ApplyRequest(int Screen, string Path);

    private readonly WallpaperService _wallpaperService;
    private readonly CursorWarpService _cursorWarpService;
    private readonly ConfigService _configService;

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;

    public RuntimeInfo? CurrentRuntime { get; private set; }

    public event Action<int?>? OpenPickerRequested;
    public event Action? ShowMainWindowRequested;
    public event Action? IdentifyScreensRequested;

    public LocalApiServer(
        WallpaperService wallpaperService,
        CursorWarpService cursorWarpService,
        ConfigService configService)
    {
        _wallpaperService = wallpaperService;
        _cursorWarpService = cursorWarpService;
        _configService = configService;
    }

    public RuntimeInfo Start(int configuredPort)
    {
        Stop();

        Exception? lastError = null;
        for (int offset = 0; offset <= 20; offset++)
        {
            int candidate = configuredPort + offset;
            if (candidate > 65535) break;

            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{candidate}/");
            try
            {
                listener.Start();
                _listener = listener;
                _cts = new CancellationTokenSource();

                CurrentRuntime = new RuntimeInfo
                {
                    ProcessId = Environment.ProcessId,
                    ApiPort = candidate,
                    ConfiguredPort = configuredPort,
                    PortFallbackOccurred = offset > 0,
                    StartedAtUtc = DateTime.UtcNow,
                    ApiToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant()
                };
                _configService.WriteRuntimeInfo(CurrentRuntime);
                _listenTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
                return CurrentRuntime;
            }
            catch (HttpListenerException ex)
            {
                lastError = ex;
                try { listener.Close(); } catch { }
            }
        }

        throw new InvalidOperationException(
            Loc.T($"Unable to start local HTTP API around port {configuredPort}.", $"Impossible de démarrer l'API HTTP locale autour du port {configuredPort}."),
            lastError);
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
        _configService.DeleteRuntimeInfo();
        CurrentRuntime = null;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is { IsListening: true })
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleContextAsync(ctx, ct), ct);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            var runtime = CurrentRuntime;
            string? host = ctx.Request.Headers["Host"];
            if (runtime is null ||
                string.IsNullOrWhiteSpace(host) ||
                (!host.Equals($"127.0.0.1:{runtime.ApiPort}", StringComparison.OrdinalIgnoreCase) &&
                 !host.Equals($"localhost:{runtime.ApiPort}", StringComparison.OrdinalIgnoreCase)))
            {
                await WriteJsonAsync(ctx.Response, 403, new { ok = false, error = "Forbidden host" });
                return;
            }

            string method = ctx.Request.HttpMethod.ToUpperInvariant();
            string rawPath = ctx.Request.RawUrl ?? ctx.Request.Url?.AbsolutePath ?? "/";
            int queryIdx = rawPath.IndexOf('?');
            if (queryIdx >= 0) rawPath = rawPath[..queryIdx];

            string path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/');
            if (string.IsNullOrEmpty(path)) path = "/";

            if (method == "OPTIONS")
            {
                ctx.Response.StatusCode = 405;
                ctx.Response.Close();
                return;
            }

            if (!IsValidToken(ctx.Request.Headers[TokenHeaderName], runtime.ApiToken))
            {
                await WriteJsonAsync(ctx.Response, 401, new { ok = false, error = "Unauthorized" });
                return;
            }

            if (method == "GET" && path == "/api/status")
            {
                var payload = new
                {
                    ok = true,
                    runtime = new
                    {
                        processId = runtime.ProcessId,
                        apiPort = runtime.ApiPort,
                        configuredPort = runtime.ConfiguredPort,
                        portFallbackOccurred = runtime.PortFallbackOccurred,
                        startedAtUtc = runtime.StartedAtUtc,
                        baseUrl = runtime.BaseUrl
                    },
                    timerPaused = _wallpaperService.IsTimerPaused,
                    autoPausedByFullscreen = _wallpaperService.IsAutoPausedByFullscreen,
                    safeModeActive = _wallpaperService.IsSafeModeActive,
                    globalAutoRotateEnabled = _wallpaperService.Config.GlobalAutoRotateEnabled,
                    scheduleEnabled = _wallpaperService.Config.ScheduleEnabled,
                    nextRotationSeconds = _wallpaperService.GetNextRotationRemaining() is { } rem
                        ? (int?)Math.Ceiling(rem.TotalSeconds)
                        : null,
                    favoritesCount = _wallpaperService.Config.FavoritePaths.Count,
                    blacklistCount = _wallpaperService.Config.BlacklistedPaths.Count,
                    monitors = _wallpaperService.Monitors.Select(m =>
                    {
                        var prof = _wallpaperService.GetProfile(m);
                        return new
                        {
                            index = m.Index,
                            displayName = m.DisplayName,
                            gdiName = m.GdiName,
                            devicePath = m.DevicePath,
                            x = m.X,
                            y = m.Y,
                            width = m.Width,
                            height = m.Height,
                            isPrimary = m.IsPrimary,
                            isLocked = m.IsLocked,
                            orientation = m.Orientation.ToString(),
                            fitMode = prof?.FitMode.ToString() ?? "Fill",
                            currentWallpaperPath = m.CurrentWallpaperPath,
                            safeWallpaperPath = prof?.SafeWallpaperPath,
                            folders = prof is not null
                                ? _wallpaperService.GetFoldersSnapshot(prof).Select(f => new { f.Id, f.Name, f.Path })
                                : []
                        };
                    }),
                    scenes = _wallpaperService.GetScenesSnapshot().Select(sc => new
                    {
                        id = sc.Id,
                        name = sc.Name,
                        screenCount = sc.WallpapersByDevice.Count
                    })
                };
                await WriteJsonAsync(ctx.Response, 200, payload);
                return;
            }

            if (method == "POST" && path == "/api/ui/picker")
            {
                int? screen = int.TryParse(ctx.Request.QueryString["screen"], out int s) ? s : null;
                OpenPickerRequested?.Invoke(screen);
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, action = "picker", screen });
                return;
            }

            if (method == "POST" && path == "/api/ui/show")
            {
                ShowMainWindowRequested?.Invoke();
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, action = "show" });
                return;
            }

            if (method == "POST" && path == "/api/ui/identify")
            {
                IdentifyScreensRequested?.Invoke();
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, action = "identify" });
                return;
            }

            if (method == "GET" && path == "/api/scenes")
            {
                var scenes = _wallpaperService.GetScenesSnapshot().Select(sc => new
                {
                    id = sc.Id,
                    name = sc.Name,
                    updatedAtUtc = sc.UpdatedAtUtc,
                    screenCount = sc.WallpapersByDevice.Count,
                    wallpapersByDevice = sc.WallpapersByDevice
                });
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, scenes });
                return;
            }

            if (method == "POST" && path == "/api/scenes/save")
            {
                string name = ctx.Request.QueryString["name"] ?? "Scene";
                var saved = _wallpaperService.SaveCurrentAsScene(name);
                await WriteJsonAsync(ctx.Response, 200, new
                {
                    ok = true,
                    scene = new
                    {
                        id = saved.Id,
                        name = saved.Name,
                        screenCount = saved.WallpapersByDevice.Count
                    }
                });
                return;
            }

            if (method == "POST" && rawPath.StartsWith("/api/scenes/apply/", StringComparison.OrdinalIgnoreCase))
            {
                string key = Uri.UnescapeDataString(rawPath["/api/scenes/apply/".Length..]);
                bool exists = _wallpaperService.GetScenesSnapshot().Any(sc =>
                    string.Equals(sc.Id, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(sc.Name, key, StringComparison.OrdinalIgnoreCase));
                if (!exists)
                {
                    await WriteJsonAsync(ctx.Response, 404, new
                    {
                        ok = false,
                        error = Loc.T($"Scene '{key}' not found.", $"Scène '{key}' introuvable.")
                    });
                    return;
                }

                var res = await _wallpaperService.ApplySceneAsync(key, ct);
                if (res.Count == 0)
                {
                    await WriteJsonAsync(ctx.Response, 400, new
                    {
                        ok = false,
                        error = Loc.T(
                            "Scene contains no valid existing wallpaper files for connected screens.",
                            "La scène ne contient aucun fichier valide pour les écrans connectés.")
                    });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, scene = key, applied = res });
                return;
            }

            if (method == "POST" && path == "/api/wallpaper/random/all")
            {
                var res = await _wallpaperService.RandomAllAsync(ct);
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, applied = res });
                return;
            }

            if (method == "POST" && path == "/api/wallpaper/safe")
            {
                bool wasSafe = _wallpaperService.IsSafeModeActive;
                var res = await _wallpaperService.ToggleSafeModeAsync(ct);
                int count = res.Values.Count(v => !string.IsNullOrWhiteSpace(v));
                bool ok = count > 0 || (wasSafe && !_wallpaperService.IsSafeModeActive);
                await WriteJsonAsync(ctx.Response, ok ? 200 : 400, new
                {
                    ok,
                    safeModeActive = _wallpaperService.IsSafeModeActive,
                    count,
                    applied = res,
                    timerPaused = _wallpaperService.IsTimerPaused
                });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/wallpaper/safe/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/wallpaper/safe/".Length..];
                if (!TryResolveScreen(idStr, out int screenId))
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = ScreenNotFoundMessage(idStr) });
                    return;
                }

                string? applied = await _wallpaperService.ApplySafeModeScreenAsync(screenId, ct);
                if (applied is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new
                    {
                        ok = false,
                        error = Loc.T($"No SFW wallpaper configured for Screen {screenId}.", $"Aucun fond SFW configuré pour Écran {screenId}.")
                    });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, path = applied });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/wallpaper/lock/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/wallpaper/lock/".Length..];
                if (!TryResolveScreen(idStr, out int screenId))
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = ScreenNotFoundMessage(idStr) });
                    return;
                }

                bool isLocked = bool.TryParse(ctx.Request.QueryString["locked"], out bool explicitLock)
                    ? _wallpaperService.SetScreenLock(screenId, explicitLock)
                    : _wallpaperService.ToggleScreenLock(screenId);

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, isLocked });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/wallpaper/random/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/wallpaper/random/".Length..];
                if (!TryResolveScreen(idStr, out int screenId))
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = ScreenNotFoundMessage(idStr) });
                    return;
                }

                string folder = ctx.Request.QueryString["folder"] ?? "ACTIVE";
                string? applied = await _wallpaperService.RandomScreenAsync(screenId, folder, ct);
                if (applied is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = Loc.T("No image available.", "Aucune image disponible.") });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, folder, path = applied });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/wallpaper/prev/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/wallpaper/prev/".Length..];
                if (!TryResolveScreen(idStr, out int screenId))
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = ScreenNotFoundMessage(idStr) });
                    return;
                }

                string? applied = await _wallpaperService.PreviousWallpaperAsync(screenId, ct);
                if (applied is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = Loc.T("No previous wallpaper.", "Aucun fond d'écran précédent.") });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, path = applied });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/wallpaper/next/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/wallpaper/next/".Length..];
                if (!TryResolveScreen(idStr, out int screenId))
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = ScreenNotFoundMessage(idStr) });
                    return;
                }

                string? applied = await _wallpaperService.NextWallpaperAsync(screenId, ct);
                if (applied is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = Loc.T("No next wallpaper.", "Aucun fond d'écran suivant.") });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, path = applied });
                return;
            }

            if (method == "POST" && path == "/api/wallpaper/apply")
            {
                var parsed = await TryParseApplyPathAsync(ctx.Request, ct);
                if (!parsed.Ok)
                {
                    await WriteJsonAsync(ctx.Response, parsed.ErrorStatus, new { ok = false, error = parsed.ErrorMessage });
                    return;
                }

                bool ok = await _wallpaperService.ApplyWallpaperAsync(parsed.Screen, parsed.Path!, recordHistory: true, ct: ct);
                await WriteJsonAsync(ctx.Response, ok ? 200 : 400, new { ok, screen = parsed.Screen, path = parsed.Path });
                return;
            }

            if (method == "POST" && path == "/api/wallpaper/apply-all")
            {
                var parsed = await TryParseApplyPathAsync(ctx.Request, ct);
                if (!parsed.Ok)
                {
                    await WriteJsonAsync(ctx.Response, parsed.ErrorStatus, new { ok = false, error = parsed.ErrorMessage });
                    return;
                }

                var res = await _wallpaperService.ApplyWallpaperToAllUnlockedAsync(parsed.Path!, ct);
                bool ok = res.Values.Any(v => v != null);
                await WriteJsonAsync(ctx.Response, ok ? 200 : 400, new { ok, applied = res });
                return;
            }

            if (method == "POST" && path == "/api/wallpaper/span")
            {
                var parsed = await TryParseApplyPathAsync(ctx.Request, ct);
                if (!parsed.Ok)
                {
                    await WriteJsonAsync(ctx.Response, parsed.ErrorStatus, new { ok = false, error = parsed.ErrorMessage });
                    return;
                }

                var res = await _wallpaperService.ApplyPanoramicWallpaperAsync(parsed.Path!, null, ct);
                bool ok = res.Count > 0;
                await WriteJsonAsync(ctx.Response, ok ? 200 : 400, new { ok, applied = res });
                return;
            }

            if (method == "POST" && path == "/api/timer/pause")
            {
                _wallpaperService.PauseTimer();
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, timerPaused = true });
                return;
            }

            if (method == "POST" && path == "/api/timer/resume")
            {
                _wallpaperService.ResumeTimer();
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, timerPaused = false });
                return;
            }

            if (method == "POST" && path == "/api/timer/toggle")
            {
                bool paused = _wallpaperService.ToggleTimerPause();
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, timerPaused = paused });
                return;
            }

            if (method == "POST" && path == "/api/cursor/next")
            {
                var target = _cursorWarpService.WarpNext();
                if (target is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = Loc.T("No screen detected.", "Aucun écran détecté.") });
                    return;
                }
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = target.Index, displayName = target.DisplayName });
                return;
            }

            if (method == "POST" && path == "/api/cursor/prev")
            {
                var target = _cursorWarpService.WarpPrevious();
                if (target is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = Loc.T("No screen detected.", "Aucun écran détecté.") });
                    return;
                }
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = target.Index, displayName = target.DisplayName });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/cursor/screen/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/cursor/screen/".Length..];
                if (!int.TryParse(idStr, out int screenId))
                {
                    await WriteJsonAsync(ctx.Response, 400, new { ok = false, error = Loc.T("Invalid screen identifier.", "Identifiant d'écran invalide.") });
                    return;
                }
                var target = _cursorWarpService.WarpToScreen(screenId);
                if (target is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = ScreenNotFoundMessage(idStr) });
                    return;
                }
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = target.Index, displayName = target.DisplayName });
                return;
            }

            await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = Loc.T($"Unknown route: {method} {path}", $"Route inconnue : {method} {path}") });
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(ctx.Response, 500, new { ok = false, error = ex.Message });
            }
            catch
            {
            }
        }
    }

    private bool TryResolveScreen(string idStr, out int screenId) =>
        int.TryParse(idStr, out screenId) && _wallpaperService.GetMonitor(screenId) is not null;

    private static string ScreenNotFoundMessage(string idStr) =>
        Loc.T($"Screen '{idStr}' not found.", $"Écran '{idStr}' introuvable.");

    private static bool IsValidToken(string? provided, string? expected)
    {
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected))
            return false;

        byte[] providedBytes = Encoding.UTF8.GetBytes(provided);
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
        return providedBytes.Length == expectedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    private async Task<(bool Ok, int Screen, string? Path, int ErrorStatus, string? ErrorMessage)> TryParseApplyPathAsync(
        HttpListenerRequest req,
        CancellationToken ct)
    {
        if (req.ContentLength64 > MaxBodyBytes)
        {
            return (false, 0, null, 413, "Payload too large");
        }

        string? body = await ReadBoundedBodyAsync(req, MaxBodyBytes, ct);
        if (body is null)
        {
            return (false, 0, null, 413, "Payload too large");
        }

        ApplyRequest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ApplyRequest>(body, JsonOptions);
        }
        catch (JsonException)
        {
            return (false, 0, null, 400, "Invalid JSON");
        }

        if (parsed is null || !IsValidLocalWallpaperPath(parsed.Path))
        {
            return (false, 0, null, 400, "Invalid or unsupported image path");
        }

        return (true, parsed.Screen, parsed.Path, 200, null);
    }

    private static async Task<string?> ReadBoundedBodyAsync(HttpListenerRequest request, int maxBytes, CancellationToken ct)
    {
        byte[] buffer = new byte[maxBytes + 1];
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await request.InputStream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
            if (read == 0) break;
            totalRead += read;
        }

        if (totalRead > maxBytes)
            return null;

        using var ms = new MemoryStream(buffer, 0, totalRead);
        using var reader = new StreamReader(ms, request.ContentEncoding ?? Encoding.UTF8);
        return await reader.ReadToEndAsync(ct);
    }

    private static bool IsValidLocalWallpaperPath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        if (filePath.StartsWith(@"\\", StringComparison.Ordinal) ||
            filePath.StartsWith("//", StringComparison.Ordinal) ||
            !Path.IsPathFullyQualified(filePath) ||
            (Uri.TryCreate(filePath, UriKind.Absolute, out var uri) && uri.IsUnc))
        {
            return false;
        }

        return ImageProcessingService.IsSupportedImage(filePath);
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, object payload)
    {
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes);
        resp.Close();
    }

    public void Dispose()
    {
        Stop();
    }
}
