using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;

namespace WallpaperDream.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\Arrssenne_WallpaperDream_SingleInstance";

    public event Action? ThemeChanged;
    public event Action? AbyssalArtworkChanged;
    public string CurrentTheme { get; private set; } = "Obsidian";

    private Mutex? _singleInstanceMutex;
    private AppPaths? _paths;
    private ConfigService? _configService;
    private ImageProcessingService? _imageService;
    private FolderWatcherService? _watcherService;
    private WallpaperService? _wallpaperService;
    private CursorWarpService? _cursorWarpService;
    private LocalApiServer? _apiServer;
    private Services.TrayIconManager? _trayManager;
    private Services.GlobalHotkeyManager? _hotkeyManager;
    private MainWindow? _mainWindow;
    private PickerWindow? _pickerWindow;
    private AboutWindow? _aboutWindow;
    private FeedbackWindow? _feedbackWindow;
    private CursorPulseWindow? _pulseWindow;
    private bool _allowRealClose;
    private int _cleanedUp;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string? explicitDataDir = GetArgValue(e.Args, "--data-dir");

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            SignalExistingInstance(explicitDataDir);
            Shutdown(0);
            return;
        }

        int? overridePort = int.TryParse(GetArgValue(e.Args, "--port"), out int p) ? p : null;
        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        _paths = new AppPaths(explicitDataDir);
        _configService = new ConfigService(_paths);
        _imageService = new ImageProcessingService(_paths);
        _watcherService = new FolderWatcherService(_imageService);
        _wallpaperService = new WallpaperService(
            new WindowsDesktopWallpaperBackend(),
            _configService,
            _imageService,
            _watcherService);
        ApplyLanguage(_wallpaperService.Config.Language);
        ApplyTheme(_wallpaperService.Config.Theme);
        _cursorWarpService = new CursorWarpService(_wallpaperService);
        _apiServer = new LocalApiServer(_wallpaperService, _cursorWarpService, _configService);

        if (overridePort.HasValue)
        {
            _wallpaperService.Config.ApiPort = overridePort.Value;
        }

        _apiServer.OpenPickerRequested += screen => { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => OpenPicker(screen, null)); };
        _apiServer.ShowMainWindowRequested += () => { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(ShowMainWindow); };
        _apiServer.IdentifyScreensRequested += () => { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => { if (_wallpaperService is not null) ScreenIdentifyWindow.ShowAll(_wallpaperService.Monitors); }); };
        _cursorWarpService.CursorWarped += (x, y) => { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => ShowCursorPulse(x, y)); };

        try
        {
            _apiServer.Start(_wallpaperService.Config.ApiPort);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                Loc.T($"Local HTTP API failed to start: {ex.Message}", $"L'API HTTP locale n'a pas pu démarrer : {ex.Message}"),
                "Wallpaper Dream",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        _hotkeyManager = new Services.GlobalHotkeyManager();
        _hotkeyManager.HotkeyPressed += actionId => { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => _ = ExecuteActionAsync(actionId)); };
        _hotkeyManager.RegisterAll(_wallpaperService.Config.Hotkeys);

        _trayManager = new Services.TrayIconManager(
            _wallpaperService,
            _cursorWarpService,
            onShowMain: ShowMainWindow,
            onOpenPicker: () => OpenPicker(null, null),
            onExit: ExitApplication,
            onOpenAbout: () => OpenAboutWindow(_mainWindow?.IsVisible == true ? _mainWindow : null),
            onOpenFeedback: () => OpenFeedbackWindow(_mainWindow?.IsVisible == true ? _mainWindow : null),
            onIdentifyScreens: () => ScreenIdentifyWindow.ShowAll(_wallpaperService.Monitors));

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionEnding += OnSessionEnding;

        _mainWindow = new MainWindow(
            _paths,
            _wallpaperService,
            _cursorWarpService,
            _imageService,
            _watcherService,
            _apiServer,
            _hotkeyManager,
            () => _allowRealClose,
            OpenPicker,
            OpenSafePicker,
            ExitApplication);

        if (!startMinimized)
        {
            ShowMainWindow();
        }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
        var helper = new System.Windows.Interop.WindowInteropHelper(_mainWindow);
        WindowInterop.BringToFrontReliable(helper.Handle);
    }

    public void OpenAboutWindow(Window? owner = null)
    {
        if (_aboutWindow is null)
        {
            _aboutWindow = new AboutWindow();
            if (owner is not null && owner.IsVisible)
            {
                _aboutWindow.Owner = owner;
            }
            _aboutWindow.Closed += (_, _) => _aboutWindow = null;
            _aboutWindow.Show();
        }
        else
        {
            if (_aboutWindow.WindowState == WindowState.Minimized)
            {
                _aboutWindow.WindowState = WindowState.Normal;
            }
            _aboutWindow.Activate();
        }

        var helper = new System.Windows.Interop.WindowInteropHelper(_aboutWindow);
        WindowInterop.BringToFrontReliable(helper.Handle);
    }

    public void OpenFeedbackWindow(Window? owner = null)
    {
        if (_feedbackWindow is null)
        {
            _feedbackWindow = new FeedbackWindow();
            if (owner is not null && owner.IsVisible)
            {
                _feedbackWindow.Owner = owner;
            }
            _feedbackWindow.Closed += (_, _) => _feedbackWindow = null;
            _feedbackWindow.Show();
        }
        else
        {
            if (_feedbackWindow.WindowState == WindowState.Minimized)
            {
                _feedbackWindow.WindowState = WindowState.Normal;
            }
            _feedbackWindow.Activate();
        }

        var helper = new System.Windows.Interop.WindowInteropHelper(_feedbackWindow);
        WindowInterop.BringToFrontReliable(helper.Handle);
    }

    public void ApplyLanguage(string? lang)
    {
        string normalized = Loc.NormalizeLanguage(lang);
        Loc.SetLanguage(normalized);

        var targetUri = new Uri($"Resources/Strings.{normalized}.xaml", UriKind.Relative);
        var dicts = Resources.MergedDictionaries;
        int existingIdx = -1;
        for (int i = 0; i < dicts.Count; i++)
        {
            string? src = dicts[i].Source?.OriginalString;
            if (!string.IsNullOrEmpty(src) && src.Contains("Resources/Strings.", StringComparison.OrdinalIgnoreCase))
            {
                existingIdx = i;
                break;
            }
        }

        var replacement = new ResourceDictionary { Source = targetUri };
        if (existingIdx >= 0)
        {
            dicts[existingIdx] = replacement;
        }
        else
        {
            dicts.Add(replacement);
        }

        if (_wallpaperService is not null)
        {
            ConfigService.EnsureDefaultHotkeys(
                _wallpaperService.Config,
                Math.Max(1, Math.Max(_wallpaperService.Monitors.Count, _wallpaperService.Config.Screens.Count)));
        }

        _trayManager?.RebuildMenu();
    }

    public static string NormalizeTheme(string? theme)
    {
        string? t = theme?.Trim();
        if (string.Equals(t, "Lcars", StringComparison.OrdinalIgnoreCase)) return "Lcars";
        if (string.Equals(t, "Abyssal", StringComparison.OrdinalIgnoreCase)) return "Abyssal";
        return "Obsidian";
    }

    public void ApplyTheme(string? theme)
    {
        string normalized = NormalizeTheme(theme);
        CurrentTheme = normalized;

        var targetUri = normalized switch
        {
            "Lcars" => new Uri("Themes/LcarsTheme.xaml", UriKind.Relative),
            "Abyssal" => new Uri("Themes/AbyssalTheme.xaml", UriKind.Relative),
            _ => new Uri("Themes/DarkTheme.xaml", UriKind.Relative)
        };

        var dicts = Resources.MergedDictionaries;
        int existingIdx = -1;
        for (int i = 0; i < dicts.Count; i++)
        {
            string? src = dicts[i].Source?.OriginalString;
            if (!string.IsNullOrEmpty(src) && src.Contains("Themes/", StringComparison.OrdinalIgnoreCase))
            {
                existingIdx = i;
                break;
            }
        }

        var replacement = new ResourceDictionary { Source = targetUri };
        if (existingIdx >= 0)
        {
            dicts[existingIdx] = replacement;
        }
        else
        {
            dicts.Insert(0, replacement);
        }

        ThemeChanged?.Invoke();
        _trayManager?.RebuildMenu();
    }

    public static string NormalizeAbyssalArtwork(string? artwork)
    {
        string? a = artwork?.Trim();
        if (string.Equals(a, "Seedream", StringComparison.OrdinalIgnoreCase)) return "Seedream";
        if (string.Equals(a, "Tentacles", StringComparison.OrdinalIgnoreCase)) return "Tentacles";
        if (string.Equals(a, "Custom", StringComparison.OrdinalIgnoreCase)) return "Custom";
        return "Pirate";
    }

    public void NotifyAbyssalArtworkChanged() => AbyssalArtworkChanged?.Invoke();

    internal static ImageSource LoadAbyssalSideImage(string? artwork, string? customPath)
    {
        string mode = NormalizeAbyssalArtwork(artwork);
        if (mode == "Custom" && !string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            var custom = TryLoadBitmapFromDisk(customPath);
            if (custom is not null)
            {
                return custom;
            }
        }

        string pack = mode switch
        {
            "Seedream" => "pack://application:,,,/Assets/abyssal_seedream_side.png",
            "Tentacles" => "pack://application:,,,/Assets/abyssal_tentacles_side.png",
            _ => "pack://application:,,,/Assets/abyssal_side.png"
        };
        return LoadPackBitmap(pack);
    }

    internal static (ImageSource Left, ImageSource Right) LoadAbyssalBannerImages(string? artwork)
    {
        bool pureTentacles = NormalizeAbyssalArtwork(artwork) == "Tentacles";
        string leftUri = pureTentacles
            ? "pack://application:,,,/Assets/abyssal_tentacles_banner_left.png"
            : "pack://application:,,,/Assets/abyssal_banner_left.png";
        string rightUri = pureTentacles
            ? "pack://application:,,,/Assets/abyssal_tentacles_banner_right.png"
            : "pack://application:,,,/Assets/abyssal_banner_right.png";
        return (LoadPackBitmap(leftUri), LoadPackBitmap(rightUri));
    }

    private static BitmapImage LoadPackBitmap(string packUri)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(packUri, UriKind.Absolute);
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static BitmapImage? TryLoadBitmapFromDisk(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            {
                using var decoded = SixLabors.ImageSharp.Image.Load(bytes);
                using var pngStream = new MemoryStream();
                SixLabors.ImageSharp.ImageExtensions.SaveAsPng(decoded, pngStream);
                pngStream.Position = 0;
                return DecodeStreamBitmap(pngStream);
            }

            try
            {
                using var rawStream = new MemoryStream(bytes);
                return DecodeStreamBitmap(rawStream);
            }
            catch
            {
                using var decoded = SixLabors.ImageSharp.Image.Load(bytes);
                using var pngStream = new MemoryStream();
                SixLabors.ImageSharp.ImageExtensions.SaveAsPng(decoded, pngStream);
                pngStream.Position = 0;
                return DecodeStreamBitmap(pngStream);
            }
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage DecodeStreamBitmap(Stream stream)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = stream;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    public void OpenPicker(int? screenIndex, string? folderId = null)
    {
        if (_wallpaperService is null || _imageService is null || _watcherService is null) return;

        if (_pickerWindow is null)
        {
            _pickerWindow = new PickerWindow(_wallpaperService, _imageService, _watcherService);
        }

        _pickerWindow.OpenForScreen(screenIndex, folderId);
    }

    public void OpenSafePicker(int screenIndex)
    {
        if (_wallpaperService is null || _imageService is null || _watcherService is null) return;

        if (_pickerWindow is null)
        {
            _pickerWindow = new PickerWindow(_wallpaperService, _imageService, _watcherService);
        }

        _pickerWindow.OpenForSafeModeSelection(screenIndex);
    }

    private void ShowCursorPulse(int x, int y)
    {
        _pulseWindow ??= new CursorPulseWindow();
        _pulseWindow.ShowPulseAt(x, y);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            _wallpaperService?.RefreshMonitors();
            _trayManager?.RebuildMenu();
            if (_wallpaperService is not null && _hotkeyManager is not null)
            {
                _hotkeyManager.RegisterAll(_wallpaperService.Config.Hotkeys);
            }
        });
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e) => CleanupResources();

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupResources();
        base.OnExit(e);
    }

    private async Task ExecuteActionAsync(string actionId)
    {
        if (_wallpaperService is null || _cursorWarpService is null) return;

        if (actionId == "picker.open")
        {
            OpenPicker(null);
            return;
        }
        if (actionId == "wallpaper.random.all")
        {
            await _wallpaperService.RandomAllAsync();
            return;
        }
        if (actionId == "wallpaper.safe")
        {
            await _wallpaperService.ToggleSafeModeAsync();
            return;
        }
        if (actionId == "timer.toggle")
        {
            _wallpaperService.ToggleTimerPause();
            return;
        }
        if (actionId == "cursor.next")
        {
            _cursorWarpService.WarpNext();
            return;
        }
        if (actionId == "cursor.prev")
        {
            _cursorWarpService.WarpPrevious();
            return;
        }
        if (actionId.StartsWith("cursor.screen.", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(actionId["cursor.screen.".Length..], out int cursorScreen))
        {
            _cursorWarpService.WarpToScreen(cursorScreen);
            return;
        }
        if (actionId.StartsWith("wallpaper.prev.", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(actionId["wallpaper.prev.".Length..], out int prevScreen))
        {
            await _wallpaperService.PreviousWallpaperAsync(prevScreen);
            return;
        }
        if (actionId.StartsWith("wallpaper.next.", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(actionId["wallpaper.next.".Length..], out int nextScreen))
        {
            await _wallpaperService.NextWallpaperAsync(nextScreen);
            return;
        }
        if (actionId.StartsWith("scene.apply.", StringComparison.OrdinalIgnoreCase))
        {
            string sceneId = actionId["scene.apply.".Length..];
            if (!string.IsNullOrWhiteSpace(sceneId))
            {
                await _wallpaperService.ApplySceneAsync(sceneId);
            }
            return;
        }
        if (actionId.StartsWith("wallpaper.lock.", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(actionId["wallpaper.lock.".Length..], out int lockScreen))
        {
            _wallpaperService.ToggleScreenLock(lockScreen);
            return;
        }
        if (actionId.StartsWith("wallpaper.random.", StringComparison.OrdinalIgnoreCase))
        {
            string rest = actionId["wallpaper.random.".Length..];
            var parts = rest.Split('.');
            if (int.TryParse(parts[0], out int screenId))
            {
                string folder = parts.Length >= 2 ? parts[1] : "ACTIVE";
                await _wallpaperService.RandomScreenAsync(screenId, folder);
            }
        }
    }

    private void CleanupResources()
    {
        if (Interlocked.Exchange(ref _cleanedUp, 1) != 0) return;

        _allowRealClose = true;
        try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
        try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
        try { ScreenIdentifyWindow.CloseAll(); } catch { }

        try { _hotkeyManager?.Dispose(); } catch { }
        try { _trayManager?.Dispose(); } catch { }
        try { _apiServer?.Dispose(); } catch { }
        try { _watcherService?.Dispose(); } catch { }
        try { _wallpaperService?.Dispose(); } catch { }
        try { _pickerWindow?.ForceClose(); } catch { }
        try { _aboutWindow?.Close(); } catch { }
        try { _feedbackWindow?.Close(); } catch { }
        try { _pulseWindow?.Close(); } catch { }
        try { _mainWindow?.Close(); } catch { }
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        try { _singleInstanceMutex?.Dispose(); } catch { }
    }

    public void ExitApplication()
    {
        _allowRealClose = true;
        CleanupResources();
        Shutdown(0);
    }

    private static void SignalExistingInstance(string? customDataDir = null)
    {
        try
        {
            int port = 8771;
            string? token = null;
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(customDataDir))
            {
                candidates.Add(System.IO.Path.Combine(customDataDir, "runtime.json"));
            }
            candidates.Add(System.IO.Path.Combine(AppContext.BaseDirectory, "runtime.json"));
            candidates.Add(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WallpaperDream",
                "runtime.json"));
            foreach (string path in candidates)
            {
                if (!System.IO.File.Exists(path)) continue;
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
                    if (doc.RootElement.TryGetProperty("processId", out var pidProp) && pidProp.TryGetInt32(out int pid))
                    {
                        try
                        {
                            using var proc = System.Diagnostics.Process.GetProcessById(pid);
                            if (proc.HasExited) continue;
                        }
                        catch (ArgumentException)
                        {
                            continue;
                        }
                        catch (InvalidOperationException)
                        {
                            continue;
                        }
                    }

                    if (doc.RootElement.TryGetProperty("apiPort", out var p) && p.TryGetInt32(out int parsed))
                    {
                        port = parsed;
                        if (doc.RootElement.TryGetProperty("apiToken", out var t) &&
                            t.ValueKind == System.Text.Json.JsonValueKind.String)
                        {
                            token = t.GetString();
                        }
                        break;
                    }
                }
                catch
                {
                }
            }

            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var req = new System.Net.Http.HttpRequestMessage(
                System.Net.Http.HttpMethod.Post,
                $"http://127.0.0.1:{port}/api/ui/show")
            {
                Content = new System.Net.Http.StringContent(string.Empty)
            };
            if (!string.IsNullOrEmpty(token))
            {
                req.Headers.TryAddWithoutValidation(LocalApiServer.TokenHeaderName, token);
            }
            http.SendAsync(req).GetAwaiter().GetResult();
        }
        catch
        {
        }
    }

    private static string? GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    internal static Icon LoadAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app_icon.ico", UriKind.Absolute);
            var streamInfo = GetResourceStream(uri);
            if (streamInfo is not null)
            {
                return new Icon(streamInfo.Stream);
            }
        }
        catch
        {
        }
        return SystemIcons.Application;
    }
}
