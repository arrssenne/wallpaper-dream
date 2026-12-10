using System.Drawing;
using System.Windows;
using Microsoft.Win32;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;

namespace WallpaperDream.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\Arrssenne_WallpaperDream_SingleInstance";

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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            SignalExistingInstance();
            Shutdown(0);
            return;
        }

        string? explicitDataDir = GetArgValue(e.Args, "--data-dir");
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
        _cursorWarpService = new CursorWarpService(_wallpaperService);
        _apiServer = new LocalApiServer(_wallpaperService, _cursorWarpService, _configService);

        if (overridePort.HasValue)
        {
            _wallpaperService.Config.ApiPort = overridePort.Value;
        }

        _apiServer.OpenPickerRequested += screen => Dispatcher.Invoke(() => OpenPicker(screen, null));
        _apiServer.ShowMainWindowRequested += () => Dispatcher.Invoke(ShowMainWindow);
        _cursorWarpService.CursorWarped += (x, y) => Dispatcher.Invoke(() => ShowCursorPulse(x, y));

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
        _hotkeyManager.HotkeyPressed += actionId => Dispatcher.Invoke(() => _ = ExecuteActionAsync(actionId));
        _hotkeyManager.RegisterAll(_wallpaperService.Config.Hotkeys);

        _trayManager = new Services.TrayIconManager(
            _wallpaperService,
            _cursorWarpService,
            onShowMain: ShowMainWindow,
            onOpenPicker: () => OpenPicker(null, null),
            onExit: ExitApplication,
            onOpenAbout: () => OpenAboutWindow(_mainWindow?.IsVisible == true ? _mainWindow : null),
            onOpenFeedback: () => OpenFeedbackWindow(_mainWindow?.IsVisible == true ? _mainWindow : null));

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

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
                Math.Max(1, _wallpaperService.Monitors.Count));
        }

        _trayManager?.RebuildMenu();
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

    public void ExitApplication()
    {
        _allowRealClose = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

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
        try { _singleInstanceMutex?.ReleaseMutex(); _singleInstanceMutex?.Dispose(); } catch { }

        Shutdown(0);
    }

    private static void SignalExistingInstance()
    {
        try
        {
            int port = 8771;
            string[] candidates =
            [
                System.IO.Path.Combine(AppContext.BaseDirectory, "runtime.json"),
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WallpaperDream",
                    "runtime.json")
            ];
            foreach (string path in candidates)
            {
                if (!System.IO.File.Exists(path)) continue;
                using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("apiPort", out var p) && p.TryGetInt32(out int parsed))
                {
                    port = parsed;
                    break;
                }
            }

            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var content = new System.Net.Http.StringContent(string.Empty);
            http.PostAsync($"http://127.0.0.1:{port}/api/ui/show", content).GetAwaiter().GetResult();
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
