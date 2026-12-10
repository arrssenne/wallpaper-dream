using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WallpaperDream.Core.Models;

namespace WallpaperDream.Core.Services;

public sealed class LocalApiServer : IDisposable
{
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
                _listenTask = Task.Run(() => AcceptLoopAsync(_cts.Token));

                CurrentRuntime = new RuntimeInfo
                {
                    ProcessId = Environment.ProcessId,
                    ApiPort = candidate,
                    ConfiguredPort = configuredPort,
                    PortFallbackOccurred = offset > 0,
                    StartedAtUtc = DateTime.UtcNow
                };
                _configService.WriteRuntimeInfo(CurrentRuntime);
                return CurrentRuntime;
            }
            catch (HttpListenerException ex)
            {
                lastError = ex;
                try { listener.Close(); } catch { }
            }
        }

        throw new InvalidOperationException(
            $"Impossible de démarrer l'API HTTP locale autour du port {configuredPort}.", lastError);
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
            string method = ctx.Request.HttpMethod.ToUpperInvariant();
            string path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/');
            if (string.IsNullOrEmpty(path)) path = "/";

            if (method == "OPTIONS")
            {
                ctx.Response.StatusCode = 204;
                AddCorsHeaders(ctx.Response);
                ctx.Response.Close();
                return;
            }

            if (method == "GET" && path == "/api/status")
            {
                var payload = new
                {
                    ok = true,
                    runtime = CurrentRuntime,
                    timerPaused = _wallpaperService.IsTimerPaused,
                    safeModeActive = _wallpaperService.IsSafeModeActive,
                    globalAutoRotateEnabled = _wallpaperService.Config.GlobalAutoRotateEnabled,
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
                            orientation = m.Orientation.ToString(),
                            fitMode = prof?.FitMode.ToString() ?? "Fill",
                            currentWallpaperPath = m.CurrentWallpaperPath,
                            safeWallpaperPath = prof?.SafeWallpaperPath,
                            folders = prof?.Folders.Select(f => new { f.Id, f.Name, f.Path }) ?? []
                        };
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
                if (!int.TryParse(idStr, out int screenId) || _wallpaperService.GetMonitor(screenId) is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = $"Écran '{idStr}' introuvable." });
                    return;
                }

                string? applied = await _wallpaperService.ApplySafeModeScreenAsync(screenId, ct);
                if (applied is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = $"Aucun fond SFW configuré pour Écran {screenId}." });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, path = applied });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/wallpaper/random/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/wallpaper/random/".Length..];
                if (!int.TryParse(idStr, out int screenId) || _wallpaperService.GetMonitor(screenId) is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = $"Écran '{idStr}' introuvable." });
                    return;
                }

                string folder = ctx.Request.QueryString["folder"] ?? "ACTIVE";
                string? applied = await _wallpaperService.RandomScreenAsync(screenId, folder, ct);
                if (applied is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = "Aucune image disponible." });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, folder, path = applied });
                return;
            }

            if (method == "POST" && path.StartsWith("/api/wallpaper/prev/", StringComparison.OrdinalIgnoreCase))
            {
                string idStr = path["/api/wallpaper/prev/".Length..];
                if (!int.TryParse(idStr, out int screenId) || _wallpaperService.GetMonitor(screenId) is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = $"Écran '{idStr}' introuvable." });
                    return;
                }

                string? applied = await _wallpaperService.PreviousWallpaperAsync(screenId, ct);
                if (applied is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = "Aucun fond d'écran précédent." });
                    return;
                }

                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = screenId, path = applied });
                return;
            }

            if (method == "POST" && path == "/api/wallpaper/apply")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                string body = await reader.ReadToEndAsync(ct);
                var req = JsonSerializer.Deserialize<ApplyRequest>(body, JsonOptions);
                if (req is null || string.IsNullOrWhiteSpace(req.Path))
                {
                    await WriteJsonAsync(ctx.Response, 400, new { ok = false, error = "Requête invalide (screen, path requis)." });
                    return;
                }

                bool ok = await _wallpaperService.ApplyWallpaperAsync(req.Screen, req.Path, recordHistory: true, ct: ct);
                await WriteJsonAsync(ctx.Response, ok ? 200 : 400, new { ok, screen = req.Screen, path = req.Path });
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
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = "Aucun écran détecté." });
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
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = "Aucun écran détecté." });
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
                    await WriteJsonAsync(ctx.Response, 400, new { ok = false, error = "Identifiant d'écran invalide." });
                    return;
                }
                var target = _cursorWarpService.WarpToScreen(screenId);
                if (target is null)
                {
                    await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = $"Écran '{screenId}' introuvable." });
                    return;
                }
                await WriteJsonAsync(ctx.Response, 200, new { ok = true, screen = target.Index, displayName = target.DisplayName });
                return;
            }

            await WriteJsonAsync(ctx.Response, 404, new { ok = false, error = $"Route inconnue : {method} {path}" });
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

    private static void AddCorsHeaders(HttpListenerResponse resp)
    {
        resp.Headers["Access-Control-Allow-Origin"] = "http://127.0.0.1";
        resp.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
        resp.Headers["Access-Control-Allow-Headers"] = "Content-Type";
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, object payload)
    {
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        AddCorsHeaders(resp);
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
