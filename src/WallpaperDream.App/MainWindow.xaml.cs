using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using WallpaperDream.App.Services;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;
using Clipboard = System.Windows.Clipboard;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace WallpaperDream.App;

public partial class MainWindow : Window
{
    private sealed class FolderItemVm
    {
        public required string Id { get; init; }
        public required string SlotBadge { get; init; }
        public required string Name { get; init; }
        public required string Path { get; init; }
        public required bool IncludeSubdirectories { get; init; }
        public required Visibility ActiveVisibility { get; init; }
    }

    private sealed class CursorCycleItemVm
    {
        public required string DevicePath { get; init; }
        public required string Label { get; init; }
    }

    private sealed class HotkeyItemVm
    {
        public required string ActionId { get; init; }
        public required string Label { get; init; }
        public required string GestureDisplay { get; init; }
        public required string ErrorText { get; init; }
        public required Visibility ErrorVisibility { get; init; }
    }

    private sealed class StreamDeckActionVm
    {
        public required string Title { get; init; }
        public required string WallctlCommand { get; init; }
        public required string HttpMethod { get; init; }
        public required string HttpUrl { get; init; }
    }

    private sealed class SafeModeScreenVm
    {
        public required int ScreenIndex { get; init; }
        public required string ScreenLabel { get; init; }
        public required string SafePath { get; init; }
        public required string PathDisplay { get; init; }
        public required bool HasSafePath { get; init; }
    }

    private sealed class SceneItemVm
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required string ScreensInfo { get; init; }
    }

    private sealed class ScheduleRuleItemVm
    {
        public required string Id { get; init; }
        public required string TimeOfDay { get; init; }
        public required string SummaryText { get; init; }
        public required bool Enabled { get; init; }
    }

    private readonly AppPaths _paths;
    private readonly WallpaperService _wallpaperService;
    private readonly CursorWarpService _cursorWarpService;
    private readonly ImageProcessingService _imageService;
    private readonly FolderWatcherService _watcherService;
    private readonly LocalApiServer _apiServer;
    private readonly GlobalHotkeyManager _hotkeyManager;
    private readonly Func<bool> _allowRealClose;
    private readonly Action<int?, string?> _openPicker;
    private readonly Action<int> _openSafePicker;
    private readonly Action _exitApp;

    private readonly DispatcherTimer _countdownTimer;
    private readonly DispatcherTimer _windowBoundsSaveTimer;

    private int _selectedScreenIndex = 1;
    private bool _loadingUi;
    private bool _windowPlacementInitialized;
    private bool _applyingWindowBounds;
    private string? _capturingActionId;
    private DateTime _hotkeyBannerPreserveUntilUtc;
    private List<StreamDeckActionVm> _allStreamDeckActions = [];

    public MainWindow(
        AppPaths paths,
        WallpaperService wallpaperService,
        CursorWarpService cursorWarpService,
        ImageProcessingService imageService,
        FolderWatcherService watcherService,
        LocalApiServer apiServer,
        GlobalHotkeyManager hotkeyManager,
        Func<bool> allowRealClose,
        Action<int?, string?> openPicker,
        Action<int> openSafePicker,
        Action exitApp)
    {
        _loadingUi = true;
        InitializeComponent();
        WindowStartupLocation = WindowStartupLocation.Manual;
        _loadingUi = false;
        _paths = paths;
        _wallpaperService = wallpaperService;
        _cursorWarpService = cursorWarpService;
        _imageService = imageService;
        _watcherService = watcherService;
        _apiServer = apiServer;
        _hotkeyManager = hotkeyManager;
        _allowRealClose = allowRealClose;
        _openPicker = openPicker;
        _openSafePicker = openSafePicker;
        _exitApp = exitApp;

        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(
            new Uri("pack://application:,,,/Assets/app_icon.ico", UriKind.Absolute));

        _windowBoundsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _windowBoundsSaveTimer.Tick += (_, _) =>
        {
            _windowBoundsSaveTimer.Stop();
            CaptureMainWindowBoundsIfRememberMode(saveToDisk: true);
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
            ApplyMainWindowPlacement(deferMaximize: true);
            _windowPlacementInitialized = true;
        };

        LocationChanged += (_, _) => OnMainWindowBoundsMutated();
        SizeChanged += (_, _) => OnMainWindowBoundsMutated();
        StateChanged += (_, _) => OnMainWindowBoundsMutated();

        MainMonitorMap.MonitorSelected += async idx =>
        {
            if (_selectedScreenIndex != idx)
            {
                await CommitCurrentScreenSettings(saveToDisk: true);
                _selectedScreenIndex = idx;
                RefreshScreenTab();
            }
        };
        MainMonitorMap.MonitorLockToggled += idx => _wallpaperService.ToggleScreenLock(idx);
        MainMonitorMap.FileDroppedOnMonitor += async (idx, path) => await _wallpaperService.ApplyWallpaperAsync(idx, path);
        MainMonitorMap.MonitorActionRequested += async (idx, action) =>
        {
            switch (action.ToLowerInvariant())
            {
                case "random":
                    await _wallpaperService.RandomScreenAsync(idx, "ACTIVE");
                    break;
                case "prev":
                    await _wallpaperService.PreviousWallpaperAsync(idx);
                    break;
                case "next":
                    await _wallpaperService.NextWallpaperAsync(idx);
                    break;
                case "picker":
                    _openPicker(idx, null);
                    break;
                case "sfw":
                    await _wallpaperService.ApplySafeModeScreenAsync(idx);
                    break;
                case "lock":
                    _wallpaperService.ToggleScreenLock(idx);
                    break;
                case "explorer":
                    OpenWallpaperInExplorer(idx);
                    break;
            }
        };

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _countdownTimer.Tick += (_, _) => UpdateCountdownPill();
        _countdownTimer.Start();

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                UpdateCountdownPill();
                _countdownTimer.Start();
            }
            else
            {
                _countdownTimer.Stop();
            }
        };

        _wallpaperService.StateChanged += () => Dispatcher.BeginInvoke(RefreshAll);
        _wallpaperService.StatusMessage += msg => Dispatcher.BeginInvoke(() => FooterStatusText.Text = msg);
        ((App)System.Windows.Application.Current).ThemeChanged += OnThemeChanged;

        RefreshAll();
        ApplyAbyssalArtworkToChrome();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_allowRealClose())
        {
            CaptureMainWindowBoundsIfRememberMode(saveToDisk: true);
            e.Cancel = true;
            Hide();
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        ((App)System.Windows.Application.Current).ThemeChanged -= OnThemeChanged;
        _countdownTimer.Stop();
        _windowBoundsSaveTimer.Stop();
    }

    private void OnThemeChanged()
    {
        ApplyMonitorPreviewLayout();
        ApplyAbyssalArtworkToChrome();
        SafeModeBtn.Style = (Style)FindResource(_wallpaperService.IsSafeModeActive ? "WarningButton" : "EmeraldButton");
    }

    private void RefreshAll()
    {
        _loadingUi = true;
        try
        {
            if (_wallpaperService.Monitors.Count > 0 &&
                _wallpaperService.GetMonitor(_selectedScreenIndex) is null)
            {
                _selectedScreenIndex = _wallpaperService.Monitors[0].Index;
            }

            ApplyMonitorPreviewLayout();
            TimerToggleBtn.Content = _wallpaperService.IsTimerPaused
                ? Loc.T("▶ Resume Timer", "▶ Reprendre Minuterie")
                : Loc.T("⏸ Pause Timer", "⏸ Pause Minuterie");
            SafeModeBtn.Content = _wallpaperService.IsSafeModeActive
                ? Loc.T("↩️ Exit SFW", "↩️ Quitter SFW")
                : Loc.T("🛡️ SFW Mode", "🛡️ Mode SFW");
            SafeModeBtn.Style = (Style)FindResource(_wallpaperService.IsSafeModeActive ? "WarningButton" : "EmeraldButton");

            RefreshApiStatus();
            RefreshScreenTab();
            RefreshCursorAndHotkeysTab();
            RefreshStreamDeckTab();
            RefreshSettingsTab();
            UpdateCountdownPill();
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void UpdateCountdownPill()
    {
        if (CountdownPillText is null) return;

        if (_wallpaperService.IsTimerPaused)
        {
            CountdownPillText.Text = Loc.T("⏸ Paused", "⏸ En pause");
            return;
        }

        if (_wallpaperService.IsAutoPausedByFullscreen)
        {
            CountdownPillText.Text = Loc.T("🎮 Auto-paused (Fullscreen)", "🎮 Pause auto (Plein écran)");
            return;
        }

        TimeSpan? remaining = _wallpaperService.GetNextRotationRemaining();
        if (!remaining.HasValue || remaining.Value == TimeSpan.MaxValue)
        {
            CountdownPillText.Text = Loc.T("⏱ Timer off", "⏱ Minuterie off");
            return;
        }

        if (remaining.Value <= TimeSpan.Zero)
        {
            CountdownPillText.Text = Loc.T("⏱ Rolling soon...", "⏱ Changement imminent...");
            return;
        }

        TimeSpan r = remaining.Value;
        string fmt = r.TotalHours >= 1
            ? $"{(int)r.TotalHours}h {r.Minutes:D2}m"
            : r.TotalMinutes >= 1
                ? $"{(int)r.TotalMinutes}m {r.Seconds:D2}s"
                : $"{r.Seconds}s";
        CountdownPillText.Text = Loc.T($"⏱ Next in {fmt}", $"⏱ Prochain dans {fmt}");
    }

    private void RefreshApiStatus()
    {
        var rt = _apiServer.CurrentRuntime;
        if (rt is null)
        {
            ApiStatusText.Text = Loc.T("API: stopped", "API : arrêtée");
            ApiRuntimeDetails.Text = Loc.T("Server stopped", "Serveur arrêté");
            return;
        }

        ApiStatusText.Text = rt.PortFallbackOccurred
            ? Loc.T($"API: 127.0.0.1:{rt.ApiPort} (fallback from {rt.ConfiguredPort})", $"API : 127.0.0.1:{rt.ApiPort} (repli depuis {rt.ConfiguredPort})")
            : Loc.T($"API: 127.0.0.1:{rt.ApiPort}", $"API : 127.0.0.1:{rt.ApiPort}");
        if (!ApiPortBox.IsKeyboardFocused)
        {
            ApiPortBox.Text = _wallpaperService.Config.ApiPort.ToString();
        }
        ApiRuntimeDetails.Text = Loc.T(
            $"Running on {rt.BaseUrl} • runtime.json: {_paths.RuntimePath}",
            $"Actif sur {rt.BaseUrl} • runtime.json : {_paths.RuntimePath}");
    }

    private void RefreshScreenTab()
    {
        bool prevLoading = _loadingUi;
        _loadingUi = true;
        try
        {
            var mon = _wallpaperService.GetMonitor(_selectedScreenIndex);
            var prof = mon is null ? null : _wallpaperService.GetProfile(mon);

            if (mon is null || prof is null)
            {
                ScreenConfigHeader.Text = Loc.T("No screen detected", "Aucun écran détecté");
                ScreenHardwareInfo.Text = string.Empty;
                CurrentWallpaperLabel.Text = "—";
                OpenCurrentWallpaperBtn.IsEnabled = false;
                FoldersListBox.ItemsSource = null;
                return;
            }

            ScreenConfigHeader.Text = Loc.T($"{mon.DisplayName} (Screen {mon.Index})", $"{mon.DisplayName} (Écran {mon.Index})");
            ScreenHardwareInfo.Text = $"{mon.GdiName} • {mon.Width}×{mon.Height} • {mon.OrientationLabel} • Pos ({mon.X}, {mon.Y})";
            if (!ScreenAliasBox.IsKeyboardFocused)
            {
                ScreenAliasBox.Text = prof.Alias;
            }
            SelectComboByTag(FitModeCombo, prof.FitMode.ToString());
            AmbientBlurCheck.IsChecked = prof.AmbientBlurFill;
            UpdateBandColorPreview(NormalizeHexColor(prof.BackgroundHex));
            UpdateBorderFillHint();
            SelectComboByTag(OrientationFilterCombo, prof.OrientationFilter.ToString());
            ScreenAutoRotateCheck.IsChecked = prof.AutoRotateEnabled;
            if (!ScreenAutoMinutesBox.IsKeyboardFocused)
            {
                ScreenAutoMinutesBox.Text = prof.AutoRotateMinutes.ToString();
            }

            string? currentPath = mon.CurrentWallpaperPath;
            CurrentWallpaperLabel.Text = Loc.T(
                $"Current wallpaper: {currentPath ?? "—"}",
                $"Fond actuel : {currentPath ?? "—"}");
            OpenCurrentWallpaperBtn.IsEnabled = !string.IsNullOrWhiteSpace(currentPath) && File.Exists(currentPath);

            var items = new List<FolderItemVm>(prof.Folders.Count);
            for (int i = 0; i < prof.Folders.Count; i++)
            {
                var f = prof.Folders[i];
                string badge = i < 26 ? ((char)('A' + i)).ToString() : (i + 1).ToString();
                bool isActive = string.Equals(f.Id, prof.ActiveFolderId, StringComparison.OrdinalIgnoreCase);
                items.Add(new FolderItemVm
                {
                    Id = f.Id,
                    SlotBadge = badge,
                    Name = f.Name,
                    Path = f.Path,
                    IncludeSubdirectories = f.IncludeSubdirectories,
                    ActiveVisibility = isActive ? Visibility.Visible : Visibility.Collapsed
                });
            }
            FoldersListBox.ItemsSource = items;
        }
        finally
        {
            _loadingUi = prevLoading;
        }
    }

    private void RefreshCursorAndHotkeysTab(string? overrideBanner = null)
    {
        SelectComboByTag(CursorModeCombo, _wallpaperService.Config.CursorWarpMode.ToString());
        CursorPulseCheck.IsChecked = _wallpaperService.Config.CursorPulseEnabled;

        var cycle = _cursorWarpService.GetCycleOrder();
        CursorCycleList.ItemsSource = cycle.Select(m => new CursorCycleItemVm
        {
            DevicePath = m.DevicePath,
            Label = Loc.T($"Screen {m.Index} — {m.DisplayName} ({m.Width}×{m.Height})", $"Écran {m.Index} — {m.DisplayName} ({m.Width}×{m.Height})")
        }).ToList();

        CursorDirectButtonsPanel.Children.Clear();
        foreach (var mon in _wallpaperService.Monitors)
        {
            int targetIdx = mon.Index;
            var btn = new System.Windows.Controls.Button
            {
                Content = Loc.T($"Screen {targetIdx}", $"Écran {targetIdx}"),
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = Loc.T($"Warp cursor to {mon.DisplayName} ({mon.Width}×{mon.Height})", $"Téléporter le curseur sur {mon.DisplayName} ({mon.Width}×{mon.Height})")
            };
            btn.Click += (_, _) => _cursorWarpService.WarpToScreen(targetIdx);
            CursorDirectButtonsPanel.Children.Add(btn);
        }

        if (overrideBanner is not null)
        {
            HotkeyCaptureBanner.Text = overrideBanner;
            if (string.IsNullOrEmpty(_capturingActionId))
            {
                _hotkeyBannerPreserveUntilUtc = DateTime.UtcNow.AddSeconds(4);
            }
        }
        else if (string.IsNullOrEmpty(_capturingActionId) && DateTime.UtcNow >= _hotkeyBannerPreserveUntilUtc)
        {
            HotkeyCaptureBanner.Text = Loc.T(
                "Click « Capture » then press a key combo (e.g. Ctrl+Alt+1). Esc to cancel.",
                "Clique sur « Capturer » puis appuie sur une combinaison (ex. Ctrl+Alt+1). Échap pour annuler.");
        }

        HotkeysListBox.ItemsSource = _wallpaperService.Config.Hotkeys.Select(h =>
        {
            _hotkeyManager.ErrorsByAction.TryGetValue(h.ActionId, out string? err);
            bool capturing = string.Equals(_capturingActionId, h.ActionId, StringComparison.OrdinalIgnoreCase);
            return new HotkeyItemVm
            {
                ActionId = h.ActionId,
                Label = h.Label,
                GestureDisplay = capturing
                    ? Loc.T("Waiting...", "En attente...")
                    : (string.IsNullOrWhiteSpace(h.Gesture) ? Loc.T("None", "Aucun") : h.Gesture),
                ErrorText = err ?? string.Empty,
                ErrorVisibility = string.IsNullOrWhiteSpace(err) ? Visibility.Collapsed : Visibility.Visible
            };
        }).ToList();
    }

    private void RefreshStreamDeckTab()
    {
        int port = _apiServer.CurrentRuntime?.ApiPort ?? _wallpaperService.Config.ApiPort;
        string baseUrl = $"http://127.0.0.1:{port}";
        string exeDir = AppContext.BaseDirectory.TrimEnd('\\');
        string wallctlExe = Path.Combine(exeDir, "wallctl.exe");
        string wallctlPrefix = $"\"{wallctlExe}\"";

        var list = new List<StreamDeckActionVm>
        {
            new() { Title = Loc.T("JSON Status", "État JSON (Status)"), WallctlCommand = $"{wallctlPrefix} status", HttpMethod = "GET", HttpUrl = $"{baseUrl}/api/status" },
            new() { Title = Loc.T("Open Quick Visual Picker", "Ouvrir le Sélecteur Visuel"), WallctlCommand = $"{wallctlPrefix} picker", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/ui/picker" },
            new() { Title = Loc.T("Identify Screens", "Identifier les écrans"), WallctlCommand = $"{wallctlPrefix} identify", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/ui/identify" },
            new() { Title = Loc.T("Global Random (all screens)", "Aléatoire Global (tous les écrans)"), WallctlCommand = $"{wallctlPrefix} random all", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/wallpaper/random/all" },
            new() { Title = Loc.T("SFW Mode (toggle all screens)", "Mode SFW (bascule tous écrans)"), WallctlCommand = $"{wallctlPrefix} safe", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/wallpaper/safe" },
            new() { Title = Loc.T("Cursor: Next screen (1→2→3)", "Curseur : Écran suivant (1→2→3)"), WallctlCommand = $"{wallctlPrefix} cursor next", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/cursor/next" },
            new() { Title = Loc.T("Cursor: Previous screen (3→2→1)", "Curseur : Écran précédent (3→2→1)"), WallctlCommand = $"{wallctlPrefix} cursor prev", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/cursor/prev" },
            new() { Title = Loc.T("Timer: Pause / Resume", "Minuterie : Pause / Reprendre"), WallctlCommand = $"{wallctlPrefix} timer toggle", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/timer/toggle" }
        };

        foreach (var mon in _wallpaperService.Monitors)
        {
            int idx = mon.Index;
            var prof = _wallpaperService.GetProfile(mon);
            list.Add(new() { Title = Loc.T($"Screen {idx}: Quick Visual Picker", $"Écran {idx} : Sélecteur Visuel"), WallctlCommand = $"{wallctlPrefix} picker {idx}", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/ui/picker?screen={idx}" });
            list.Add(new() { Title = Loc.T($"Screen {idx}: Random (Active)", $"Écran {idx} : Aléatoire (Actif)"), WallctlCommand = $"{wallctlPrefix} random {idx}", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/wallpaper/random/{idx}" });
            if (prof is not null)
            {
                for (int f = 0; f < prof.Folders.Count; f++)
                {
                    string slot = f < 26 ? ((char)('A' + f)).ToString() : (f + 1).ToString();
                    string folderName = string.IsNullOrWhiteSpace(prof.Folders[f].Name) ? slot : prof.Folders[f].Name;
                    list.Add(new()
                    {
                        Title = Loc.T($"Screen {idx}: Random Folder {slot} ({folderName})", $"Écran {idx} : Aléatoire Dossier {slot} ({folderName})"),
                        WallctlCommand = $"{wallctlPrefix} random {idx} {slot}",
                        HttpMethod = "POST",
                        HttpUrl = $"{baseUrl}/api/wallpaper/random/{idx}?folder={Uri.EscapeDataString(slot)}"
                    });
                }
            }
            list.Add(new() { Title = Loc.T($"Screen {idx}: Next wallpaper", $"Écran {idx} : Fond suivant"), WallctlCommand = $"{wallctlPrefix} next {idx}", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/wallpaper/next/{idx}" });
            list.Add(new() { Title = Loc.T($"Screen {idx}: Previous wallpaper", $"Écran {idx} : Fond précédent"), WallctlCommand = $"{wallctlPrefix} prev {idx}", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/wallpaper/prev/{idx}" });
            list.Add(new() { Title = Loc.T($"Screen {idx}: Lock / Unlock", $"Écran {idx} : Verrouiller / Déverrouiller"), WallctlCommand = $"{wallctlPrefix} lock {idx}", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/wallpaper/lock/{idx}" });
            list.Add(new() { Title = Loc.T($"Screen {idx}: SFW wallpaper", $"Écran {idx} : Fond SFW"), WallctlCommand = $"{wallctlPrefix} safe {idx}", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/wallpaper/safe/{idx}" });
            list.Add(new() { Title = Loc.T($"Cursor: Go to Screen {idx}", $"Curseur : Aller à Écran {idx}"), WallctlCommand = $"{wallctlPrefix} cursor screen {idx}", HttpMethod = "POST", HttpUrl = $"{baseUrl}/api/cursor/screen/{idx}" });
        }

        foreach (var scene in _wallpaperService.Config.Scenes)
        {
            string escapedName = scene.Name.Replace("\"", "\\\"");
            list.Add(new()
            {
                Title = Loc.T($"Scene: {scene.Name}", $"Scène : {scene.Name}"),
                WallctlCommand = $"{wallctlPrefix} scene apply \"{escapedName}\"",
                HttpMethod = "POST",
                HttpUrl = $"{baseUrl}/api/scenes/apply/{Uri.EscapeDataString(scene.Name)}"
            });
        }

        _allStreamDeckActions = list;
        ApplyStreamDeckFilter();
    }

    private void ApplyStreamDeckFilter()
    {
        if (StreamDeckActionsList is null) return;
        string query = StreamDeckSearchBox?.Text?.Trim() ?? string.Empty;
        List<StreamDeckActionVm> filtered = string.IsNullOrEmpty(query)
            ? _allStreamDeckActions
            : _allStreamDeckActions.Where(a =>
                a.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.WallctlCommand.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.HttpUrl.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        StreamDeckActionsList.ItemsSource = filtered;
        if (StreamDeckCountText is not null)
        {
            StreamDeckCountText.Text = string.IsNullOrEmpty(query)
                ? Loc.T($"{filtered.Count} action(s)", $"{filtered.Count} action(s)")
                : Loc.T($"{filtered.Count} / {_allStreamDeckActions.Count} action(s)", $"{filtered.Count} / {_allStreamDeckActions.Count} action(s)");
        }
    }

    private void RefreshSettingsTab()
    {
        SelectComboByTag(LanguageCombo, Loc.NormalizeLanguage(_wallpaperService.Config.Language));
        SelectComboByTag(ThemeCombo, App.NormalizeTheme(_wallpaperService.Config.Theme));
        string abyssalArt = App.NormalizeAbyssalArtwork(_wallpaperService.Config.AbyssalArtwork);
        SelectComboByTag(AbyssalArtworkCombo, abyssalArt);
        UpdateAbyssalCustomRowUi(abyssalArt);
        ApplyAbyssalArtworkToChrome();

        string winMode = WindowBoundsCalculator.NormalizeStartupMode(_wallpaperService.Config.MainWindowStartupMode);
        SelectComboByTag(MainWindowStartupModeCombo, winMode);
        PopulateMainWindowScreenCombo();
        if (!MainWinWidthBox.IsKeyboardFocused)
        {
            MainWinWidthBox.Text = (_wallpaperService.Config.MainWindowWidth ?? 1220).ToString(CultureInfo.InvariantCulture);
        }
        if (!MainWinHeightBox.IsKeyboardFocused)
        {
            MainWinHeightBox.Text = (_wallpaperService.Config.MainWindowHeight ?? 1260).ToString(CultureInfo.InvariantCulture);
        }
        UpdateCurrentBoundsReadout();
        StartWithWindowsCheck.IsChecked = StartupInterop.IsStartupEnabled();
        KeepPickerOpenSettingCheck.IsChecked = _wallpaperService.Config.KeepPickerOpenOnApply;
        GlobalAutoRotateCheck.IsChecked = _wallpaperService.Config.GlobalAutoRotateEnabled;
        if (!GlobalAutoMinutesBox.IsKeyboardFocused)
        {
            GlobalAutoMinutesBox.Text = _wallpaperService.Config.GlobalAutoRotateMinutes.ToString();
        }
        SafeModePausesTimerCheck.IsChecked = _wallpaperService.Config.SafeModePausesTimer;
        PauseFullscreenCheck.IsChecked = _wallpaperService.Config.PauseTimerOnFullscreen;
        ScheduleEnabledCheck.IsChecked = _wallpaperService.Config.ScheduleEnabled;

        SafeModeScreensList.ItemsSource = _wallpaperService.Monitors.Select(m =>
        {
            var prof = _wallpaperService.GetProfile(m);
            string safePath = prof?.SafeWallpaperPath ?? string.Empty;
            string display = string.IsNullOrWhiteSpace(safePath)
                ? Loc.T("No base wallpaper set", "Aucune image de base définie")
                : $"{Path.GetFileName(safePath)} ({safePath})";
            return new SafeModeScreenVm
            {
                ScreenIndex = m.Index,
                ScreenLabel = Loc.T($"Screen {m.Index} — {m.DisplayName} ({m.Width}×{m.Height})", $"Écran {m.Index} — {m.DisplayName} ({m.Width}×{m.Height})"),
                SafePath = safePath,
                PathDisplay = display,
                HasSafePath = !string.IsNullOrWhiteSpace(safePath) && File.Exists(safePath)
            };
        }).ToList();

        var scenes = _wallpaperService.Config.Scenes.Select(s =>
        {
            int count = s.WallpapersByDevice.Count;
            return new SceneItemVm
            {
                Id = s.Id,
                Name = s.Name,
                ScreensInfo = Loc.T($"{count} screen(s)", $"{count} écran(s)")
            };
        }).ToList();
        ScenesList.ItemsSource = scenes;
        NoScenesText.Visibility = scenes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var scheduleRules = _wallpaperService.GetScheduleRulesSnapshot().Select(r =>
        {
            string targetScreen = r.TargetScreenIndex.HasValue
                ? Loc.T($"Screen {r.TargetScreenIndex.Value}", $"Écran {r.TargetScreenIndex.Value}")
                : Loc.T("All screens", "Tous les écrans");
            string actionSummary = r.ActionKind switch
            {
                ScheduleActionKind.SwitchActiveFolder => Loc.T(
                    $"Switch folder → {r.TargetFolderOrScene} ({targetScreen})",
                    $"Dossier actif → {r.TargetFolderOrScene} ({targetScreen})"),
                ScheduleActionKind.ApplyScene => Loc.T(
                    $"Apply scene → {r.TargetFolderOrScene}",
                    $"Appliquer scène → {r.TargetFolderOrScene}"),
                ScheduleActionKind.ToggleSafeMode => Loc.T(
                    "Toggle SFW mode",
                    "Basculer mode SFW"),
                _ => r.ActionKind.ToString()
            };
            if (r.RollImmediately && r.ActionKind == ScheduleActionKind.SwitchActiveFolder)
            {
                actionSummary += Loc.T(" • roll now", " • changer tout de suite");
            }
            string summary = string.IsNullOrWhiteSpace(r.Name)
                ? actionSummary
                : $"{r.Name} — {actionSummary}";
            return new ScheduleRuleItemVm
            {
                Id = r.Id,
                TimeOfDay = r.TimeOfDay,
                SummaryText = summary,
                Enabled = r.Enabled
            };
        }).ToList();
        ScheduleRulesList.ItemsSource = scheduleRules;
        NoScheduleRulesText.Visibility = scheduleRules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        StorageModeText.Text = _paths.IsPortableMode
            ? Loc.T($"Portable mode active: {_paths.DataDirectory}", $"Mode portable actif : {_paths.DataDirectory}")
            : Loc.T($"AppData mode active: {_paths.DataDirectory}", $"Mode AppData actif : {_paths.DataDirectory}");

        var stats = _imageService.GetCacheStats();
        double totalMb = (stats.ThumbBytes + stats.RenderedBytes) / (1024.0 * 1024.0);
        CacheStatsText.Text = Loc.T(
            $"Current cache: {stats.ThumbCount} thumbnail(s), {stats.RenderedCount} pre-rendered image(s) — {totalMb:F2} MB",
            $"Cache actuel : {stats.ThumbCount} miniature(s), {stats.RenderedCount} rendu(s) pré-ajusté(s) — {totalMb:F2} Mo");

        int favCount = _wallpaperService.Config.FavoritePaths.Count;
        int blCount = _wallpaperService.Config.BlacklistedPaths.Count;
        FavoritesBlacklistText.Text = Loc.T(
            $"⭐ {favCount} favorite(s) • 🚫 {blCount} hidden",
            $"⭐ {favCount} favori(s) • 🚫 {blCount} masqué(s)");
        ClearBlacklistBtn.Visibility = blCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // --- Actions rapides barre du haut ---

    private async void RandomAll_Click(object sender, RoutedEventArgs e) => await _wallpaperService.RandomAllAsync();
    private async void ApplySafeMode_Click(object sender, RoutedEventArgs e) => await _wallpaperService.ToggleSafeModeAsync();
    private void OpenPicker_Click(object sender, RoutedEventArgs e) => _openPicker(_selectedScreenIndex, null);
    private void TimerToggle_Click(object sender, RoutedEventArgs e) => _wallpaperService.ToggleTimerPause();
    private void RefreshMonitors_Click(object sender, RoutedEventArgs e) => _wallpaperService.RefreshMonitors();
    private void IdentifyScreens_Click(object sender, RoutedEventArgs e) => ScreenIdentifyWindow.ShowAll(_wallpaperService.Monitors);
    private void OpenFeedback_Click(object sender, RoutedEventArgs e) => ((App)System.Windows.Application.Current).OpenFeedbackWindow(this);
    private void OpenAbout_Click(object sender, RoutedEventArgs e) => ((App)System.Windows.Application.Current).OpenAboutWindow(this);

    // --- Onglet Écrans & Dossiers ---

    private async void FitModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        await CommitCurrentScreenSettings(saveToDisk: true);
    }

    private async void ScreenSettingField_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        await CommitCurrentScreenSettings(saveToDisk: true);
    }

    private async void ScreenSettingField_KeyDown(object sender, KeyEventArgs e)
    {
        if (_loadingUi || e.Key != Key.Enter) return;
        e.Handled = true;
        await CommitCurrentScreenSettings(saveToDisk: true);
        if (sender is UIElement el)
        {
            el.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
    }

    private async void OrientationFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        await CommitCurrentScreenSettings(saveToDisk: true);
    }

    private async void ScreenAutoRotateCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        await CommitCurrentScreenSettings(saveToDisk: true);
    }

    private async void AmbientBlurCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;

        prof.AmbientBlurFill = AmbientBlurCheck.IsChecked == true;
        if (FitModeCombo.SelectedItem is ComboBoxItem fitItem &&
            Enum.TryParse<FitMode>(fitItem.Tag?.ToString(), out var fit))
        {
            prof.FitMode = fit;
        }

        bool switchedToFit = false;
        if (prof.AmbientBlurFill && (prof.FitMode == FitMode.Fill || prof.FitMode == FitMode.Stretch))
        {
            prof.FitMode = FitMode.Fit;
            switchedToFit = true;
            bool prevLoading = _loadingUi;
            _loadingUi = true;
            try
            {
                SelectComboByTag(FitModeCombo, FitMode.Fit.ToString());
            }
            finally
            {
                _loadingUi = prevLoading;
            }
        }

        _wallpaperService.SaveConfig();
        UpdateBorderFillHint();
        await _wallpaperService.ReapplyCurrentWallpaperAsync(_selectedScreenIndex);
        if (switchedToFit)
        {
            FooterStatusText.Text = Loc.T(
                $"Ambient blur enabled on Screen {_selectedScreenIndex} (switched to Fit).",
                $"Fond flouté ambiant activé sur Écran {_selectedScreenIndex} (mode passé en Ajuster).");
        }
    }

    private async void PickBandColor_Click(object sender, RoutedEventArgs e)
    {
        string currentHex = NormalizeHexColor(BandColorHexBox.Text);
        System.Drawing.Color currentDrawingColor;
        try
        {
            currentDrawingColor = System.Drawing.ColorTranslator.FromHtml(currentHex);
        }
        catch
        {
            currentDrawingColor = System.Drawing.Color.FromArgb(13, 11, 20);
        }

        using var dlg = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = currentDrawingColor
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            string hex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            await ApplyBandColorAsync(hex);
        }
    }

    private async void PresetBandColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hex })
        {
            await ApplyBandColorAsync(hex);
        }
    }

    private async void BandColorHexBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        await CommitBandColorFromBoxAsync();
    }

    private async void BandColorHexBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (_loadingUi || e.Key != Key.Enter) return;
        e.Handled = true;
        await CommitBandColorFromBoxAsync();
        BandColorHexBox.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
    }

    private async Task CommitBandColorFromBoxAsync()
    {
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;

        string normalized = NormalizeHexColor(BandColorHexBox.Text, string.Empty);
        if (string.IsNullOrEmpty(normalized))
        {
            UpdateBandColorPreview(NormalizeHexColor(prof.BackgroundHex));
            return;
        }

        if (!string.Equals(normalized, prof.BackgroundHex, StringComparison.OrdinalIgnoreCase))
        {
            await ApplyBandColorAsync(normalized);
        }
        else
        {
            UpdateBandColorPreview(normalized);
        }
    }

    private async Task ApplyBandColorAsync(string rawHex)
    {
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;

        string hex = NormalizeHexColor(rawHex, prof.BackgroundHex);
        prof.BackgroundHex = hex;
        if (FitModeCombo.SelectedItem is ComboBoxItem fitItem &&
            Enum.TryParse<FitMode>(fitItem.Tag?.ToString(), out var fit))
        {
            prof.FitMode = fit;
        }

        if (prof.FitMode == FitMode.Fill || prof.FitMode == FitMode.Stretch)
        {
            prof.FitMode = FitMode.Fit;
            bool prevLoading = _loadingUi;
            _loadingUi = true;
            try
            {
                SelectComboByTag(FitModeCombo, FitMode.Fit.ToString());
            }
            finally
            {
                _loadingUi = prevLoading;
            }
        }

        if (prof.AmbientBlurFill)
        {
            prof.AmbientBlurFill = false;
            bool prevLoading = _loadingUi;
            _loadingUi = true;
            try
            {
                AmbientBlurCheck.IsChecked = false;
            }
            finally
            {
                _loadingUi = prevLoading;
            }
        }

        _wallpaperService.SaveConfig();
        UpdateBandColorPreview(hex);
        UpdateBorderFillHint();
        await _wallpaperService.ReapplyCurrentWallpaperAsync(_selectedScreenIndex);
        FooterStatusText.Text = Loc.T(
            $"Band color {hex} applied to Screen {_selectedScreenIndex}.",
            $"Couleur des bandes {hex} appliquée sur Écran {_selectedScreenIndex}.");
    }

    private void UpdateBandColorPreview(string hex)
    {
        if (BandColorHexBox is null || BandColorSwatch is null) return;
        if (!BandColorHexBox.IsKeyboardFocused)
        {
            BandColorHexBox.Text = hex;
        }
        try
        {
            if (System.Windows.Media.ColorConverter.ConvertFromString(hex) is System.Windows.Media.Color c)
            {
                BandColorSwatch.Background = new System.Windows.Media.SolidColorBrush(c);
            }
        }
        catch
        {
        }
    }

    private void UpdateBorderFillHint()
    {
        if (BorderFillHintText is null || FitModeCombo is null || AmbientBlurCheck is null || BandColorHexBox is null)
        {
            return;
        }

        FitMode fit = FitMode.Fill;
        if (FitModeCombo.SelectedItem is ComboBoxItem fitItem &&
            Enum.TryParse<FitMode>(fitItem.Tag?.ToString(), out var parsed))
        {
            fit = parsed;
        }

        if (fit == FitMode.Fit || fit == FitMode.Center)
        {
            BorderFillHintText.Text = AmbientBlurCheck.IsChecked == true
                ? Loc.T("Active on this screen: ambient blurred fill (uncheck to use solid color).", "Actif sur cet écran : fond flouté ambiant (décoche pour utiliser la couleur unie).")
                : Loc.T($"Active on this screen: solid bars {BandColorHexBox.Text}.", $"Actif sur cet écran : bandes unies {BandColorHexBox.Text}.");
        }
        else
        {
            BorderFillHintText.Text = Loc.T(
                "No bars in Fill/Stretch — choose « Fit » or « Center » to preview.",
                "Sans bandes en mode Remplir/Étirer — choisis « Ajuster (Fit) » ou « Centrer (Center) » pour voir l'effet.");
        }
    }

    private static string NormalizeHexColor(string? raw, string fallback = "#0D0B14")
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string s = raw.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length != 7) return fallback;
        for (int i = 1; i < 7; i++)
        {
            char c = s[i];
            bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex) return fallback;
        }
        return s.ToUpperInvariant();
    }

    private async void SaveScreenProfile_Click(object sender, RoutedEventArgs e)
    {
        bool changed = await CommitCurrentScreenSettings(saveToDisk: true);
        if (!changed)
        {
            _wallpaperService.SaveConfig();
        }
        FooterStatusText.Text = Loc.T(
            $"Settings saved for Screen {_selectedScreenIndex}.",
            $"Réglages enregistrés pour Écran {_selectedScreenIndex}.");
    }

    private async Task<bool> CommitCurrentScreenSettings(bool saveToDisk = true)
    {
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return false;

        var oldFit = prof.FitMode;
        bool oldBlur = prof.AmbientBlurFill;
        string oldBg = prof.BackgroundHex;
        bool changed = false;

        string newAlias = ScreenAliasBox.Text.Trim();
        if (!string.Equals(prof.Alias, newAlias, StringComparison.Ordinal))
        {
            prof.Alias = newAlias;
            changed = true;
        }

        if (FitModeCombo.SelectedItem is ComboBoxItem fitItem &&
            Enum.TryParse<FitMode>(fitItem.Tag?.ToString(), out var fit) &&
            prof.FitMode != fit)
        {
            prof.FitMode = fit;
            changed = true;
        }

        bool newBlur = AmbientBlurCheck.IsChecked == true;
        if (prof.AmbientBlurFill != newBlur)
        {
            prof.AmbientBlurFill = newBlur;
            changed = true;
        }

        string newBg = NormalizeHexColor(BandColorHexBox.Text, prof.BackgroundHex);
        if (!string.Equals(prof.BackgroundHex, newBg, StringComparison.OrdinalIgnoreCase))
        {
            prof.BackgroundHex = newBg;
            changed = true;
        }

        if (OrientationFilterCombo.SelectedItem is ComboBoxItem orientItem &&
            Enum.TryParse<OrientationFilter>(orientItem.Tag?.ToString(), out var orient) &&
            prof.OrientationFilter != orient)
        {
            prof.OrientationFilter = orient;
            changed = true;
        }

        bool newAuto = ScreenAutoRotateCheck.IsChecked == true;
        if (prof.AutoRotateEnabled != newAuto)
        {
            prof.AutoRotateEnabled = newAuto;
            changed = true;
        }

        if (int.TryParse(ScreenAutoMinutesBox.Text, out int mins) && mins >= 1)
        {
            if (prof.AutoRotateMinutes != mins)
            {
                prof.AutoRotateMinutes = mins;
                changed = true;
            }
        }
        else
        {
            bool prevLoading = _loadingUi;
            _loadingUi = true;
            try
            {
                ScreenAutoMinutesBox.Text = prof.AutoRotateMinutes.ToString();
            }
            finally
            {
                _loadingUi = prevLoading;
            }
        }

        UpdateBandColorPreview(prof.BackgroundHex);
        UpdateBorderFillHint();

        if (saveToDisk && changed)
        {
            _wallpaperService.SaveConfig();
        }

        if (oldFit != prof.FitMode ||
            oldBlur != prof.AmbientBlurFill ||
            !string.Equals(oldBg, prof.BackgroundHex, StringComparison.OrdinalIgnoreCase))
        {
            await _wallpaperService.ReapplyCurrentWallpaperAsync(_selectedScreenIndex);
        }

        return changed;
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;

        var dialog = new OpenFolderDialog
        {
            Title = Loc.T($"Choose an image folder for Screen {_selectedScreenIndex}", $"Choisir un dossier d'images pour Écran {_selectedScreenIndex}")
        };
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FolderName)) return;

        AddFolderToProfile(prof, dialog.FolderName);
        _wallpaperService.SaveConfig();
    }

    private void FoldersListBox_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths &&
            paths.Any(Directory.Exists))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void FoldersListBox_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) ||
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] paths)
        {
            return;
        }

        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;

        int added = 0;
        foreach (string path in paths)
        {
            if (Directory.Exists(path) &&
                !prof.Folders.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                AddFolderToProfile(prof, path);
                added++;
            }
        }

        if (added > 0)
        {
            _wallpaperService.SaveConfig();
            FooterStatusText.Text = Loc.T(
                $"Added {added} folder(s) to Screen {_selectedScreenIndex}.",
                $"{added} dossier(s) ajouté(s) à Écran {_selectedScreenIndex}.");
        }
    }

    private static void AddFolderToProfile(ScreenProfile prof, string folderPath)
    {
        string dirName = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
        if (string.IsNullOrWhiteSpace(dirName)) dirName = Loc.T("Folder", "Dossier");

        var folder = new WallpaperFolderConfig
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = dirName,
            Path = folderPath,
            IncludeSubdirectories = false
        };
        prof.Folders.Add(folder);
        prof.ActiveFolderId ??= folder.Id;
    }

    private void CopyFoldersTo_Click(object sender, RoutedEventArgs e)
    {
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null || prof.Folders.Count == 0)
        {
            MessageBox.Show(
                Loc.T("No folders on the current screen to copy.", "Aucun dossier sur l'écran actuel à copier."),
                "Wallpaper Dream",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var targets = _wallpaperService.Monitors
            .Where(m => m.Index != _selectedScreenIndex)
            .Select(m => (m.Index, Label: Loc.T($"Screen {m.Index} — {m.DisplayName} ({m.Width}×{m.Height})", $"Écran {m.Index} — {m.DisplayName} ({m.Width}×{m.Height})")))
            .ToList();

        if (targets.Count == 0)
        {
            MessageBox.Show(
                Loc.T("Only one monitor is connected.", "Un seul écran est connecté."),
                "Wallpaper Dream",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        int? targetIdx;
        if (targets.Count == 1)
        {
            var confirm = MessageBox.Show(
                Loc.T(
                    $"Copy folders from Screen {_selectedScreenIndex} to {targets[0].Label}?",
                    $"Copier les dossiers de l'Écran {_selectedScreenIndex} vers {targets[0].Label} ?"),
                "Wallpaper Dream",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
            targetIdx = targets[0].Index;
        }
        else
        {
            targetIdx = PromptTargetScreenDialog(targets);
            if (!targetIdx.HasValue) return;
        }

        _wallpaperService.CopyFoldersToScreen(_selectedScreenIndex, targetIdx.Value);
        FooterStatusText.Text = Loc.T(
            $"Copied folders from Screen {_selectedScreenIndex} to Screen {targetIdx.Value}.",
            $"Dossiers copiés de l'Écran {_selectedScreenIndex} vers l'Écran {targetIdx.Value}.");
    }

    private void OpenFolderImages_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string folderId }) return;
        _openPicker(_selectedScreenIndex, folderId);
    }

    private void SetActiveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id }) return;
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;
        prof.ActiveFolderId = id;
        _wallpaperService.SaveConfig();
    }

    private void RenameFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id }) return;
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        var folder = prof?.Folders.FirstOrDefault(f => f.Id == id);
        if (folder is null) return;

        string? newName = PromptTextDialog(
            Loc.T("Rename Folder", "Renommer le dossier"),
            Loc.T("New folder name (e.g. Day, Night, Favorites):", "Nouveau nom du dossier (ex. Jour, Nuit, Favoris) :"),
            folder.Name);
        if (!string.IsNullOrWhiteSpace(newName))
        {
            folder.Name = newName.Trim();
            _wallpaperService.SaveConfig();
        }
    }

    private void FolderSubdir_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.CheckBox cb || cb.Tag is not string id) return;
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        var folder = prof?.Folders.FirstOrDefault(f => f.Id == id);
        if (folder is null) return;
        folder.IncludeSubdirectories = cb.IsChecked == true;
        _wallpaperService.SaveConfig();
    }

    private void MoveFolderUp_Click(object sender, RoutedEventArgs e) => MoveFolder(sender, -1);
    private void MoveFolderDown_Click(object sender, RoutedEventArgs e) => MoveFolder(sender, +1);

    private void MoveFolder(object sender, int delta)
    {
        if (sender is not FrameworkElement { Tag: string id }) return;
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;
        int idx = prof.Folders.FindIndex(f => f.Id == id);
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= prof.Folders.Count) return;
        (prof.Folders[idx], prof.Folders[target]) = (prof.Folders[target], prof.Folders[idx]);
        _wallpaperService.SaveConfig();
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id }) return;
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        if (prof is null) return;
        prof.Folders.RemoveAll(f => f.Id == id);
        if (string.Equals(prof.ActiveFolderId, id, StringComparison.OrdinalIgnoreCase))
        {
            prof.ActiveFolderId = prof.Folders.FirstOrDefault()?.Id;
        }
        _wallpaperService.SaveConfig();
    }

    private async void RandomScreenActive_Click(object sender, RoutedEventArgs e) => await _wallpaperService.RandomScreenAsync(_selectedScreenIndex, "ACTIVE");
    private async void RandomScreenA_Click(object sender, RoutedEventArgs e) => await _wallpaperService.RandomScreenAsync(_selectedScreenIndex, "A");
    private async void RandomScreenB_Click(object sender, RoutedEventArgs e) => await _wallpaperService.RandomScreenAsync(_selectedScreenIndex, "B");
    private async void PrevScreen_Click(object sender, RoutedEventArgs e) => await _wallpaperService.PreviousWallpaperAsync(_selectedScreenIndex);
    private async void NextScreen_Click(object sender, RoutedEventArgs e) => await _wallpaperService.NextWallpaperAsync(_selectedScreenIndex);
    private void OpenPickerHere_Click(object sender, RoutedEventArgs e) => _openPicker(_selectedScreenIndex, null);
    private void WarpCursorHere_Click(object sender, RoutedEventArgs e) => _cursorWarpService.WarpToScreen(_selectedScreenIndex);
    private async void ApplySafeModeHere_Click(object sender, RoutedEventArgs e) => await _wallpaperService.ApplySafeModeScreenAsync(_selectedScreenIndex);
    private void ChooseSafeModeHere_Click(object sender, RoutedEventArgs e) => _openSafePicker(_selectedScreenIndex);
    private void ToggleLockHere_Click(object sender, RoutedEventArgs e) => _wallpaperService.ToggleScreenLock(_selectedScreenIndex);

    private void OpenCurrentWallpaper_Click(object sender, RoutedEventArgs e) => OpenWallpaperInExplorer(_selectedScreenIndex);

    private void OpenWallpaperInExplorer(int screenIndex)
    {
        var mon = _wallpaperService.GetMonitor(screenIndex);
        string? path = mon?.CurrentWallpaperPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void OpenFolderInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id }) return;
        var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
        var folder = prof?.Folders.FirstOrDefault(f => f.Id == id);
        if (folder is null || string.IsNullOrWhiteSpace(folder.Path) || !Directory.Exists(folder.Path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder.Path}\"") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    // --- Onglet Raccourcis & Curseur ---

    private void CursorSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        if (CursorModeCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<CursorWarpMode>(item.Tag?.ToString(), out var mode))
        {
            _wallpaperService.Config.CursorWarpMode = mode;
        }
        _wallpaperService.Config.CursorPulseEnabled = CursorPulseCheck.IsChecked == true;
        _wallpaperService.SaveConfig();
    }

    private void TestCursorNext_Click(object sender, RoutedEventArgs e) => _cursorWarpService.WarpNext();
    private void TestCursorPrev_Click(object sender, RoutedEventArgs e) => _cursorWarpService.WarpPrevious();

    private void CycleUp_Click(object sender, RoutedEventArgs e) => MoveCycleScreen(sender, -1);
    private void CycleDown_Click(object sender, RoutedEventArgs e) => MoveCycleScreen(sender, +1);

    private void MoveCycleScreen(object sender, int delta)
    {
        if (sender is not FrameworkElement { Tag: string devicePath }) return;
        var current = _cursorWarpService.GetCycleOrder().Select(m => m.DevicePath).ToList();
        int idx = current.FindIndex(d => string.Equals(d, devicePath, StringComparison.OrdinalIgnoreCase));
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= current.Count) return;
        (current[idx], current[target]) = (current[target], current[idx]);
        _wallpaperService.Config.CursorCycleDevicePaths = current;
        _wallpaperService.SaveConfig();
    }

    private void CaptureHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string actionId }) return;
        _capturingActionId = actionId;
        RefreshCursorAndHotkeysTab(Loc.T(
            "Capturing: press your key combo now (e.g. Ctrl+Alt+1)... Esc to cancel.",
            "Capture active : appuie maintenant sur ta combinaison (ex. Ctrl+Alt+1)... Échap pour annuler."));
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string actionId }) return;
        var binding = _wallpaperService.Config.Hotkeys.FirstOrDefault(h => h.ActionId == actionId);
        if (binding is null) return;
        binding.Gesture = string.Empty;
        _capturingActionId = null;
        _hotkeyManager.RegisterAll(_wallpaperService.Config.Hotkeys);
        _wallpaperService.SaveConfig();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (string.IsNullOrEmpty(_capturingActionId)) return;

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            _capturingActionId = null;
            RefreshCursorAndHotkeysTab(Loc.T("Capture cancelled.", "Capture annulée."));
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        var parts = new List<string>();
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());

        string raw = string.Join("+", parts);
        if (!HotkeyInterop.TryParseGesture(raw, out var parsedMods, out uint parsedVk, out string normalized))
        {
            int vkFallback = KeyInterop.VirtualKeyFromKey(key);
            if (vkFallback is >= 0x08 and <= 0xFE)
            {
                parts[^1] = $"VK_{vkFallback:X2}";
                raw = string.Join("+", parts);
            }
            if (!HotkeyInterop.TryParseGesture(raw, out parsedMods, out parsedVk, out normalized))
            {
                HotkeyCaptureBanner.Text = Loc.T(
                    $"Unsupported key ({raw}). Try another key.",
                    $"Touche non supportée ({raw}). Essaie une autre touche.");
                return;
            }
        }

        if (!HotkeyInterop.IsSafeGlobalHotkey(parsedMods, parsedVk))
        {
            HotkeyCaptureBanner.Text = Loc.T(
                $"Key '{normalized}' cannot be captured alone — combine it with Ctrl, Alt or Win (or use F1–F24).",
                $"La touche « {normalized} » ne peut pas être capturée seule — associe-la avec Ctrl, Alt ou Win (ou utilise F1–F24).");
            return;
        }

        var binding = _wallpaperService.Config.Hotkeys.FirstOrDefault(h => h.ActionId == _capturingActionId);
        _capturingActionId = null;
        if (binding is not null)
        {
            binding.Gesture = normalized;
            _hotkeyManager.RegisterAll(_wallpaperService.Config.Hotkeys);
            _wallpaperService.SaveConfig();
        }

        RefreshCursorAndHotkeysTab(Loc.T($"Hotkey assigned: {normalized}", $"Raccourci assigné : {normalized}"));
    }

    // --- Onglet Stream Deck & API ---

    private void StreamDeckSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyStreamDeckFilter();
    }

    private void ClearStreamDeckSearch_Click(object sender, RoutedEventArgs e)
    {
        StreamDeckSearchBox.Text = string.Empty;
        StreamDeckSearchBox.Focus();
    }

    private void RestartApi_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ApiPortBox.Text, out int port) || port is < 1024 or > 65535)
        {
            MessageBox.Show(Loc.T("Invalid port (1024–65535).", "Port invalide (1024–65535)."), "Wallpaper Dream", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _wallpaperService.Config.ApiPort = port;
        _wallpaperService.SaveConfig();
        try
        {
            _apiServer.Start(port);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Loc.T($"Could not start API server on port {port}: {ex.Message}", $"Impossible de démarrer le serveur API sur le port {port} : {ex.Message}"),
                "Wallpaper Dream",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        RefreshApiStatus();
        RefreshStreamDeckTab();
    }

    private void CopyText_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string text })
        {
            Clipboard.SetText(text);
            FooterStatusText.Text = Loc.T($"Copied to clipboard: {text}", $"Copié dans le presse-papiers : {text}");
        }
    }

    private async void TestApiAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: StreamDeckActionVm vm }) return;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var req = new HttpRequestMessage(vm.HttpMethod == "GET" ? HttpMethod.Get : HttpMethod.Post, vm.HttpUrl);
            string? apiToken = _apiServer.CurrentRuntime?.ApiToken;
            if (!string.IsNullOrWhiteSpace(apiToken))
            {
                req.Headers.TryAddWithoutValidation(LocalApiServer.TokenHeaderName, apiToken);
            }
            if (vm.HttpMethod != "GET")
            {
                req.Content = new StringContent(string.Empty);
            }
            using HttpResponseMessage resp = await client.SendAsync(req);
            string body = await resp.Content.ReadAsStringAsync();
            FooterStatusText.Text = Loc.T(
                $"API test ({(int)resp.StatusCode}): {body.Replace('\r', ' ').Replace('\n', ' ')}",
                $"Test API ({(int)resp.StatusCode}) : {body.Replace('\r', ' ').Replace('\n', ' ')}");
        }
        catch (Exception ex)
        {
            FooterStatusText.Text = Loc.T($"API test error: {ex.Message}", $"Erreur test API : {ex.Message}");
        }
    }

    // --- Onglet Paramètres ---

    private void ApplyMonitorPreviewLayout()
    {
        int h = Math.Clamp(_wallpaperService.Config.MonitorPreviewHeight, 140, 460);
        string mode = string.Equals(_wallpaperService.Config.MonitorPreviewMode, "PhysicalMap", StringComparison.OrdinalIgnoreCase)
            ? "PhysicalMap"
            : "Cards";
        bool useCards = mode == "Cards";

        MonitorPreviewRow.Height = new GridLength(h);
        if (PreviewHeightSlider is not null)
        {
            PreviewHeightSlider.Value = h;
        }
        if (PreviewHeightValueText is not null)
        {
            PreviewHeightValueText.Text = $"{h} px";
        }
        if (PreviewModeCombo is not null)
        {
            SelectComboByTag(PreviewModeCombo, mode);
        }

        MainMonitorMap.UpdateMonitors(_wallpaperService.Monitors, _selectedScreenIndex, _imageService, useCards);
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (LanguageCombo.SelectedItem is ComboBoxItem item && item.Tag is string langTag)
        {
            string normalized = Loc.NormalizeLanguage(langTag);
            _wallpaperService.Config.Language = normalized;
            ((App)System.Windows.Application.Current).ApplyLanguage(normalized);
            _wallpaperService.SaveConfig();
            _hotkeyBannerPreserveUntilUtc = DateTime.MinValue;
            RefreshAll();
            FooterStatusText.Text = Loc.T(
                "Language switched to English.",
                "Langue changée en Français.");
        }
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string themeTag)
        {
            string normalized = App.NormalizeTheme(themeTag);
            _wallpaperService.Config.Theme = normalized;
            ((App)System.Windows.Application.Current).ApplyTheme(normalized);
            _wallpaperService.SaveUiPreferences();
            FooterStatusText.Text = Loc.T(
                $"Visual theme switched to {normalized}.",
                $"Thème visuel changé vers {normalized}.");
        }
    }

    private void AbyssalArtworkCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (AbyssalArtworkCombo.SelectedItem is ComboBoxItem item && item.Tag is string artTag)
        {
            string normalized = App.NormalizeAbyssalArtwork(artTag);
            _wallpaperService.Config.AbyssalArtwork = normalized;
            UpdateAbyssalCustomRowUi(normalized);

            if (normalized == "Custom" &&
                (string.IsNullOrWhiteSpace(_wallpaperService.Config.AbyssalCustomImagePath) ||
                 !File.Exists(_wallpaperService.Config.AbyssalCustomImagePath)))
            {
                if (!PickCustomAbyssalImage())
                {
                    ApplyAbyssalArtworkToChrome();
                    ((App)System.Windows.Application.Current).NotifyAbyssalArtworkChanged();
                    _wallpaperService.SaveUiPreferences();
                    return;
                }
            }

            ApplyAbyssalArtworkToChrome();
            ((App)System.Windows.Application.Current).NotifyAbyssalArtworkChanged();
            _wallpaperService.SaveUiPreferences();
            FooterStatusText.Text = Loc.T(
                $"Abyssal artwork switched to {normalized}.",
                $"Illustration Abyssal changée vers {normalized}.");
        }
    }

    private void BrowseAbyssalImage_Click(object sender, RoutedEventArgs e)
    {
        PickCustomAbyssalImage();
    }

    private bool PickCustomAbyssalImage()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Choose custom Abyssal illustration", "Choisir une illustration Abyssal personnalisée"),
            Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All files (*.*)|*.*"
        };

        if (!string.IsNullOrWhiteSpace(_wallpaperService.Config.AbyssalCustomImagePath))
        {
            string? dir = Path.GetDirectoryName(_wallpaperService.Config.AbyssalCustomImagePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                dlg.InitialDirectory = dir;
            }
        }

        if (dlg.ShowDialog(this) != true)
        {
            return false;
        }

        _wallpaperService.Config.AbyssalArtwork = "Custom";
        _wallpaperService.Config.AbyssalCustomImagePath = dlg.FileName;

        _loadingUi = true;
        try
        {
            SelectComboByTag(AbyssalArtworkCombo, "Custom");
            UpdateAbyssalCustomRowUi("Custom");
        }
        finally
        {
            _loadingUi = false;
        }

        ApplyAbyssalArtworkToChrome();
        ((App)System.Windows.Application.Current).NotifyAbyssalArtworkChanged();
        _wallpaperService.SaveUiPreferences();
        FooterStatusText.Text = Loc.T(
            $"Custom Abyssal illustration loaded: {Path.GetFileName(dlg.FileName)}",
            $"Illustration Abyssal personnalisée chargée : {Path.GetFileName(dlg.FileName)}");
        return true;
    }

    private void UpdateAbyssalCustomRowUi(string normalizedArtwork)
    {
        AbyssalCustomRow.Visibility = normalizedArtwork == "Custom" ? Visibility.Visible : Visibility.Collapsed;
        string? customPath = _wallpaperService.Config.AbyssalCustomImagePath;
        AbyssalCustomPathText.Text = string.IsNullOrWhiteSpace(customPath)
            ? Loc.T("No custom image selected yet.", "Aucune image personnalisée sélectionnée.")
            : customPath;
        AbyssalCustomPathText.ToolTip = customPath;
    }

    private void ApplyAbyssalArtworkToChrome()
    {
        string artwork = App.NormalizeAbyssalArtwork(_wallpaperService.Config.AbyssalArtwork);
        AbyssalSideImage.Source = App.LoadAbyssalSideImage(artwork, _wallpaperService.Config.AbyssalCustomImagePath);
        AbyssalSideChrome.Width = artwork == "Tentacles" ? 168 : 200;
        AbyssalSideImage.HorizontalAlignment = artwork == "Tentacles"
            ? System.Windows.HorizontalAlignment.Left
            : System.Windows.HorizontalAlignment.Center;
        AbyssalSideImage.VerticalAlignment = artwork == "Tentacles"
            ? System.Windows.VerticalAlignment.Bottom
            : System.Windows.VerticalAlignment.Center;
    }

    private void PreviewModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (PreviewModeCombo.SelectedItem is ComboBoxItem item && item.Tag is string modeTag)
        {
            string mode = string.Equals(modeTag, "PhysicalMap", StringComparison.OrdinalIgnoreCase)
                ? "PhysicalMap"
                : "Cards";
            _wallpaperService.Config.MonitorPreviewMode = mode;
            _wallpaperService.SaveUiPreferences();
            MainMonitorMap.UseCardLayout = mode == "Cards";
        }
    }

    private void PreviewSizePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string raw } && int.TryParse(raw, out int h))
        {
            int clamped = Math.Clamp(h, 140, 460);
            _wallpaperService.Config.MonitorPreviewHeight = clamped;
            bool prevLoading = _loadingUi;
            _loadingUi = true;
            try
            {
                MonitorPreviewRow.Height = new GridLength(clamped);
                PreviewHeightSlider.Value = clamped;
                PreviewHeightValueText.Text = $"{clamped} px";
            }
            finally
            {
                _loadingUi = prevLoading;
            }
            _wallpaperService.SaveUiPreferences();
        }
    }

    private void PreviewHeightSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi || MonitorPreviewRow is null || PreviewHeightValueText is null || _wallpaperService is null)
        {
            return;
        }

        int h = Math.Clamp((int)Math.Round(e.NewValue), 140, 460);
        _wallpaperService.Config.MonitorPreviewHeight = h;
        MonitorPreviewRow.Height = new GridLength(h);
        PreviewHeightValueText.Text = $"{h} px";

        if (!PreviewHeightSlider.IsMouseCaptureWithin)
        {
            _wallpaperService.SaveUiPreferences();
        }
    }

    private void PreviewHeightSlider_CommitSave(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        _wallpaperService.SaveUiPreferences();
    }

    private void OnMainWindowBoundsMutated()
    {
        if (!_windowPlacementInitialized || !IsVisible || _applyingWindowBounds || WindowState == WindowState.Minimized)
        {
            return;
        }

        UpdateCurrentBoundsReadout();
        _windowBoundsSaveTimer.Stop();
        _windowBoundsSaveTimer.Start();
    }

    private void PopulateMainWindowScreenCombo()
    {
        MainWindowScreenCombo.Items.Clear();
        MainWindowScreenCombo.Items.Add(new ComboBoxItem
        {
            Content = Loc.T("Automatic (last monitor / primary)", "Automatique (dernier écran / principal)"),
            Tag = "Auto"
        });

        foreach (var mon in _wallpaperService.Monitors)
        {
            string primaryTag = mon.IsPrimary ? Loc.T("Primary", "Principal") : string.Empty;
            string meta = string.IsNullOrEmpty(primaryTag)
                ? $"{mon.ResolutionText} • {mon.OrientationLabel}"
                : $"{mon.ResolutionText} • {mon.OrientationLabel} • {primaryTag}";
            MainWindowScreenCombo.Items.Add(new ComboBoxItem
            {
                Content = Loc.T($"Screen {mon.Index} — {mon.DisplayName} ({meta})", $"Écran {mon.Index} — {mon.DisplayName} ({meta})"),
                Tag = mon.DevicePath
            });
        }

        string target = string.IsNullOrWhiteSpace(_wallpaperService.Config.MainWindowTargetScreen)
            ? "Auto"
            : _wallpaperService.Config.MainWindowTargetScreen;
        SelectComboByTag(MainWindowScreenCombo, target);
        if (MainWindowScreenCombo.SelectedIndex < 0 && MainWindowScreenCombo.Items.Count > 0)
        {
            MainWindowScreenCombo.SelectedIndex = 0;
        }
    }

    private (WindowBoundsCalculator.PixelRect TargetArea, List<WindowBoundsCalculator.PixelRect> AllAreas) ResolveTargetAndAllWorkAreas()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var allAreas = new List<WindowBoundsCalculator.PixelRect>(screens.Length);
        foreach (var sc in screens)
        {
            var wa = sc.WorkingArea;
            allAreas.Add(new WindowBoundsCalculator.PixelRect(wa.Left, wa.Top, wa.Width, wa.Height));
        }

        System.Windows.Forms.Screen? chosen = null;
        string targetKey = _wallpaperService.Config.MainWindowTargetScreen ?? "Auto";
        if (!string.Equals(targetKey, "Auto", StringComparison.OrdinalIgnoreCase))
        {
            var mon = _wallpaperService.Monitors.FirstOrDefault(m =>
                string.Equals(m.DevicePath, targetKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.GdiName, targetKey, StringComparison.OrdinalIgnoreCase));
            if (mon is not null)
            {
                chosen = screens.FirstOrDefault(s =>
                    string.Equals(s.DeviceName, mon.GdiName, StringComparison.OrdinalIgnoreCase));
            }
        }

        chosen ??= System.Windows.Forms.Screen.PrimaryScreen ?? screens.FirstOrDefault();
        if (chosen is null)
        {
            var fallback = new WindowBoundsCalculator.PixelRect(0, 0, 1920, 1040);
            allAreas.Add(fallback);
            return (fallback, allAreas);
        }

        var cwa = chosen.WorkingArea;
        return (new WindowBoundsCalculator.PixelRect(cwa.Left, cwa.Top, cwa.Width, cwa.Height), allAreas);
    }

    private void ApplyMainWindowPlacement(bool deferMaximize)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var (targetArea, allAreas) = ResolveTargetAndAllWorkAreas();
        var placement = WindowBoundsCalculator.ComputePlacement(
            _wallpaperService.Config,
            targetArea,
            allAreas,
            (int)MinWidth,
            (int)MinHeight);

        _applyingWindowBounds = true;
        try
        {
            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            WindowInterop.SetWindowBoundsPhysicalPixels(hwnd, placement.Left, placement.Top, placement.Width, placement.Height);

            if (placement.Maximize)
            {
                if (deferMaximize)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        _applyingWindowBounds = true;
                        try
                        {
                            WindowState = WindowState.Maximized;
                            UpdateCurrentBoundsReadout();
                        }
                        finally
                        {
                            _applyingWindowBounds = false;
                        }
                    }, DispatcherPriority.Loaded);
                }
                else
                {
                    WindowState = WindowState.Maximized;
                }
            }
        }
        finally
        {
            _applyingWindowBounds = false;
        }

        UpdateCurrentBoundsReadout();
    }

    private void CaptureMainWindowBoundsIfRememberMode(bool saveToDisk)
    {
        if (_applyingWindowBounds || WindowState == WindowState.Minimized) return;

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        bool isMaximized = WindowState == WindowState.Maximized;
        if (!WindowInterop.GetWindowBoundsPhysicalPixels(hwnd, out int left, out int top, out int width, out int height))
        {
            return;
        }

        if (!string.Equals(
                WindowBoundsCalculator.NormalizeStartupMode(_wallpaperService.Config.MainWindowStartupMode),
                "Remember",
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _wallpaperService.Config.MainWindowMaximized = isMaximized;
        if (!isMaximized)
        {
            _wallpaperService.Config.MainWindowLeft = left;
            _wallpaperService.Config.MainWindowTop = top;
            _wallpaperService.Config.MainWindowWidth = width;
            _wallpaperService.Config.MainWindowHeight = height;
        }

        UpdateCurrentBoundsReadout();
        if (saveToDisk)
        {
            _wallpaperService.SaveUiPreferences();
        }
    }

    private void UpdateCurrentBoundsReadout()
    {
        if (MainWinCurrentBoundsText is null) return;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero &&
            WindowInterop.GetWindowBoundsPhysicalPixels(hwnd, out int left, out int top, out int width, out int height))
        {
            string maxTag = WindowState == WindowState.Maximized ? " [Max]" : string.Empty;
            MainWinCurrentBoundsText.Text = Loc.T(
                $"Current: {width}×{height} @ ({left}, {top}){maxTag}",
                $"Actuelle : {width}×{height} à ({left}, {top}){maxTag}");
        }
    }

    private void MainWindowStartupModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (MainWindowStartupModeCombo.SelectedItem is ComboBoxItem item && item.Tag is string rawMode)
        {
            string normalized = WindowBoundsCalculator.NormalizeStartupMode(rawMode);
            _wallpaperService.Config.MainWindowStartupMode = normalized;
            if (normalized is "Tall" or "Maximized" or "Default")
            {
                ApplyMainWindowPlacement(deferMaximize: false);
            }
            _wallpaperService.SaveUiPreferences();
            FooterStatusText.Text = Loc.T(
                $"Main window startup mode set to {normalized}.",
                $"Mode d'ouverture de la fenêtre réglé sur {normalized}.");
        }
    }

    private void MainWindowScreenCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (MainWindowScreenCombo.SelectedItem is ComboBoxItem item && item.Tag is string screenTag)
        {
            _wallpaperService.Config.MainWindowTargetScreen = string.IsNullOrWhiteSpace(screenTag) ? "Auto" : screenTag;
            ApplyMainWindowPlacement(deferMaximize: false);
            _wallpaperService.SaveUiPreferences();
            FooterStatusText.Text = Loc.T(
                "Main window target monitor updated.",
                "Écran d'ouverture de la fenêtre mis à jour.");
        }
    }

    private void MainWindowPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string raw }) return;

        if (string.Equals(raw, "Maximized", StringComparison.OrdinalIgnoreCase))
        {
            _wallpaperService.Config.MainWindowStartupMode = "Maximized";
            _wallpaperService.Config.MainWindowMaximized = true;
        }
        else
        {
            var parts = raw.Split('x', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h))
            {
                _wallpaperService.Config.MainWindowStartupMode = "Custom";
                _wallpaperService.Config.MainWindowWidth = w;
                _wallpaperService.Config.MainWindowHeight = h;
                _wallpaperService.Config.MainWindowMaximized = false;
            }
        }

        _loadingUi = true;
        try
        {
            SelectComboByTag(MainWindowStartupModeCombo, _wallpaperService.Config.MainWindowStartupMode);
            if (_wallpaperService.Config.MainWindowWidth is int cw)
            {
                MainWinWidthBox.Text = cw.ToString(CultureInfo.InvariantCulture);
            }
            if (_wallpaperService.Config.MainWindowHeight is int ch)
            {
                MainWinHeightBox.Text = ch.ToString(CultureInfo.InvariantCulture);
            }
        }
        finally
        {
            _loadingUi = false;
        }

        ApplyMainWindowPlacement(deferMaximize: false);
        _wallpaperService.SaveUiPreferences();
        FooterStatusText.Text = Loc.T(
            $"Window preset applied ({raw}).",
            $"Format de fenêtre appliqué ({raw}).");
    }

    private void CaptureMainWindowBounds_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero ||
            !WindowInterop.GetWindowBoundsPhysicalPixels(hwnd, out int left, out int top, out int width, out int height))
        {
            return;
        }

        _wallpaperService.Config.MainWindowLeft = left;
        _wallpaperService.Config.MainWindowTop = top;
        _wallpaperService.Config.MainWindowWidth = width;
        _wallpaperService.Config.MainWindowHeight = height;
        _wallpaperService.Config.MainWindowMaximized = WindowState == WindowState.Maximized;

        _loadingUi = true;
        try
        {
            MainWinWidthBox.Text = width.ToString(CultureInfo.InvariantCulture);
            MainWinHeightBox.Text = height.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _loadingUi = false;
        }

        _wallpaperService.SaveUiPreferences();
        UpdateCurrentBoundsReadout();
        FooterStatusText.Text = Loc.T(
            $"Captured current window bounds: {width}×{height} @ ({left}, {top}).",
            $"Taille actuelle capturée : {width}×{height} à ({left}, {top}).");
    }

    private void ApplyMainWindowPlacementNow_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(MainWinWidthBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w))
        {
            _wallpaperService.Config.MainWindowWidth = Math.Max((int)MinWidth, w);
        }
        if (int.TryParse(MainWinHeightBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h))
        {
            _wallpaperService.Config.MainWindowHeight = Math.Max((int)MinHeight, h);
        }

        string mode = WindowBoundsCalculator.NormalizeStartupMode(_wallpaperService.Config.MainWindowStartupMode);
        if (mode == "Remember")
        {
            mode = "Custom";
            _wallpaperService.Config.MainWindowStartupMode = "Custom";
            _loadingUi = true;
            try { SelectComboByTag(MainWindowStartupModeCombo, "Custom"); }
            finally { _loadingUi = false; }
        }

        ApplyMainWindowPlacement(deferMaximize: false);
        _wallpaperService.SaveUiPreferences();
        FooterStatusText.Text = Loc.T(
            "Main window size and monitor applied.",
            "Taille et écran de la fenêtre appliqués.");
    }

    private void MonitorPreviewSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        int h = Math.Clamp((int)Math.Round(MonitorPreviewRow.ActualHeight), 140, 460);
        _wallpaperService.Config.MonitorPreviewHeight = h;
        bool prevLoading = _loadingUi;
        _loadingUi = true;
        try
        {
            MonitorPreviewRow.Height = new GridLength(h);
            PreviewHeightSlider.Value = h;
            PreviewHeightValueText.Text = $"{h} px";
        }
        finally
        {
            _loadingUi = prevLoading;
        }
        _wallpaperService.SaveUiPreferences();
    }

    private void GeneralSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;

        bool startWin = StartWithWindowsCheck.IsChecked == true;
        _wallpaperService.Config.StartWithWindows = startWin;
        StartupInterop.SetStartupEnabled(startWin);

        _wallpaperService.Config.KeepPickerOpenOnApply = KeepPickerOpenSettingCheck.IsChecked == true;
        _wallpaperService.Config.GlobalAutoRotateEnabled = GlobalAutoRotateCheck.IsChecked == true;
        if (int.TryParse(GlobalAutoMinutesBox.Text, out int gMins) && gMins >= 1)
        {
            _wallpaperService.Config.GlobalAutoRotateMinutes = gMins;
        }
        _wallpaperService.Config.SafeModePausesTimer = SafeModePausesTimerCheck.IsChecked == true;
        _wallpaperService.Config.PauseTimerOnFullscreen = PauseFullscreenCheck.IsChecked == true;
        _wallpaperService.Config.ScheduleEnabled = ScheduleEnabledCheck.IsChecked == true;
        _wallpaperService.SaveConfig();
    }

    private void PreviewSafeImage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int screenIdx }) return;
        var prof = _wallpaperService.GetProfile(screenIdx);
        if (prof is null || string.IsNullOrWhiteSpace(prof.SafeWallpaperPath) || !File.Exists(prof.SafeWallpaperPath))
        {
            return;
        }
        ImagePreviewWindow.ShowSingle(this, prof.SafeWallpaperPath);
    }

    private void BrowseSafeImage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int screenIdx }) return;
        _openSafePicker(screenIdx);
    }

    private void ClearSafeImage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int screenIdx }) return;
        var prof = _wallpaperService.GetProfile(screenIdx);
        if (prof is null) return;
        prof.SafeWallpaperPath = null;
        _wallpaperService.SaveConfig();
    }

    private void CaptureSafeFromCurrent_Click(object sender, RoutedEventArgs e)
    {
        _wallpaperService.CaptureCurrentAsSafeMode();
    }

    private void SaveCurrentScene_Click(object sender, RoutedEventArgs e)
    {
        string defaultName = Loc.T(
            $"Scene {_wallpaperService.Config.Scenes.Count + 1}",
            $"Scène {_wallpaperService.Config.Scenes.Count + 1}");
        string? name = PromptTextDialog(
            Loc.T("Save Scene", "Enregistrer la scène"),
            Loc.T("Scene name (e.g. Work, Gaming, Night):", "Nom de la scène (ex. Travail, Jeu, Nuit) :"),
            defaultName);
        if (string.IsNullOrWhiteSpace(name)) return;

        _wallpaperService.SaveCurrentAsScene(name.Trim());
        RefreshAfterSceneMutation();
    }

    private async void ApplyScene_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string sceneId }) return;
        await _wallpaperService.ApplySceneAsync(sceneId);
    }

    private void UpdateScene_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string sceneId }) return;
        _wallpaperService.UpdateSceneWithCurrent(sceneId);
        RefreshSettingsTab();
        FooterStatusText.Text = Loc.T(
            "Scene updated with current wallpapers.",
            "Scène mise à jour avec les fonds actuels.");
    }

    private void RenameScene_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string sceneId }) return;
        var scene = _wallpaperService.Config.Scenes.FirstOrDefault(s => s.Id == sceneId);
        if (scene is null) return;

        string? newName = PromptTextDialog(
            Loc.T("Rename Scene", "Renommer la scène"),
            Loc.T("New scene name:", "Nouveau nom de la scène :"),
            scene.Name);
        if (string.IsNullOrWhiteSpace(newName)) return;

        bool renamed = _wallpaperService.RenameScene(sceneId, newName.Trim());
        if (!renamed)
        {
            MessageBox.Show(
                Loc.T($"A scene named \"{newName.Trim()}\" already exists.", $"Une scène nommée « {newName.Trim()} » existe déjà."),
                "Wallpaper Dream",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }
        RefreshAfterSceneMutation();
    }

    private void DeleteScene_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string sceneId }) return;
        _wallpaperService.DeleteScene(sceneId);
        RefreshAfterSceneMutation();
    }

    private void RefreshAfterSceneMutation()
    {
        _hotkeyManager.RegisterAll(_wallpaperService.Config.Hotkeys);
        RefreshSettingsTab();
        RefreshCursorAndHotkeysTab();
        RefreshStreamDeckTab();
    }

    private void SaveGlobalMinutes_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(GlobalAutoMinutesBox.Text, out int mins) && mins >= 1)
        {
            _wallpaperService.Config.GlobalAutoRotateMinutes = mins;
            _wallpaperService.SaveConfig();
            FooterStatusText.Text = Loc.T(
                $"Global timer set to {mins} minute(s).",
                $"Minuterie globale réglée à {mins} minute(s).");
        }
    }

    private void OpenDataDir_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start("explorer.exe", $"\"{_paths.DataDirectory}\""); } catch { }
    }

    private void ClearBlacklist_Click(object sender, RoutedEventArgs e)
    {
        var res = MessageBox.Show(
            Loc.T("Clear all hidden (blacklisted) wallpapers?", "Réinitialiser la liste des fonds masqués ?"),
            "Wallpaper Dream",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        _wallpaperService.ClearBlacklist();
        RefreshSettingsTab();
        FooterStatusText.Text = Loc.T("Hidden wallpapers list cleared.", "Liste des fonds masqués vidée.");
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Export Profile", "Exporter le profil"),
            Filter = Loc.T("JSON profile (*.json)|*.json", "Profil JSON (*.json)|*.json"),
            FileName = $"WallpaperDream-profile-{DateTime.Now:yyyyMMdd}.json",
            DefaultExt = ".json"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            _wallpaperService.ExportProfile(dlg.FileName);
            FooterStatusText.Text = Loc.T($"Profile exported: {dlg.FileName}", $"Profil exporté : {dlg.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Loc.T($"Export failed: {ex.Message}", $"Échec de l'exportation : {ex.Message}"),
                "Wallpaper Dream",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Import Profile", "Importer un profil"),
            Filter = Loc.T("JSON profile (*.json)|*.json", "Profil JSON (*.json)|*.json"),
            DefaultExt = ".json"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            _wallpaperService.ImportProfile(dlg.FileName);
            ((App)System.Windows.Application.Current).ApplyLanguage(Loc.NormalizeLanguage(_wallpaperService.Config.Language));
            _hotkeyManager.RegisterAll(_wallpaperService.Config.Hotkeys);
            RefreshAll();
            FooterStatusText.Text = Loc.T($"Profile imported: {dlg.FileName}", $"Profil importé : {dlg.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Loc.T($"Import failed: {ex.Message}", $"Échec de l'importation : {ex.Message}"),
                "Wallpaper Dream",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void AddScheduleRule_Click(object sender, RoutedEventArgs e)
    {
        var rule = PromptAddScheduleRuleDialog();
        if (rule is null) return;
        _wallpaperService.AddOrUpdateScheduleRule(rule);
        RefreshSettingsTab();
    }

    private void ScheduleRuleEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.CheckBox cb || cb.Tag is not string ruleId) return;
        var existing = _wallpaperService.GetScheduleRulesSnapshot().FirstOrDefault(r => r.Id == ruleId);
        if (existing is null) return;

        existing.Enabled = cb.IsChecked == true;
        _wallpaperService.AddOrUpdateScheduleRule(existing);
    }

    private async void RunScheduleRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string ruleId }) return;
        await _wallpaperService.RunScheduleRuleNowAsync(ruleId);
    }

    private void DeleteScheduleRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string ruleId }) return;
        _wallpaperService.DeleteScheduleRule(ruleId);
        RefreshSettingsTab();
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        _imageService.ClearCache(_wallpaperService.Monitors.Select(m => m.WindowsWallpaperPath));
        RefreshSettingsTab();
        FooterStatusText.Text = Loc.T(
            "Thumbnails and rendered cache cleared (active wallpapers preserved).",
            "Cache de miniatures et rendus vidé (fonds actifs préservés).");
    }

    private void FullQuit_Click(object sender, RoutedEventArgs e) => _exitApp();

    // --- Helpers ---

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private string? PromptTextDialog(string title, string label, string initialValue)
    {
        var win = new Window
        {
            Title = title,
            Width = 420,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("BgDeepBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush")
        };
        win.SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
        };

        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8) });
        var tb = new System.Windows.Controls.TextBox { Text = initialValue, Margin = new Thickness(0, 0, 0, 12) };
        tb.SelectAll();
        panel.Children.Add(tb);

        var btns = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var ok = new System.Windows.Controls.Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = Loc.T("Cancel", "Annuler"), Width = 80, IsCancel = true };
        ok.Click += (_, _) => win.DialogResult = true;
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        panel.Children.Add(btns);

        win.Content = panel;
        tb.Focus();
        return win.ShowDialog() == true ? tb.Text : null;
    }

    private int? PromptTargetScreenDialog(List<(int Index, string Label)> targets)
    {
        var win = new Window
        {
            Title = Loc.T("Copy Folders To...", "Copier les dossiers vers..."),
            Width = 420,
            Height = 175,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("BgDeepBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush")
        };
        win.SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
        };

        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("Choose destination screen:", "Choisis l'écran de destination :"),
            Margin = new Thickness(0, 0, 0, 8)
        });
        var combo = new System.Windows.Controls.ComboBox { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var t in targets)
        {
            combo.Items.Add(new ComboBoxItem { Content = t.Label, Tag = t.Index });
        }
        combo.SelectedIndex = 0;
        panel.Children.Add(combo);

        var btns = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        var ok = new System.Windows.Controls.Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = Loc.T("Cancel", "Annuler"), Width = 80, IsCancel = true };
        ok.Click += (_, _) => win.DialogResult = true;
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        panel.Children.Add(btns);

        win.Content = panel;
        if (win.ShowDialog() == true && combo.SelectedItem is ComboBoxItem { Tag: int idx })
        {
            return idx;
        }
        return null;
    }

    private ScheduleRule? PromptAddScheduleRuleDialog()
    {
        var win = new Window
        {
            Title = Loc.T("Add Schedule Rule", "Ajouter une règle horaire"),
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("BgDeepBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush")
        };
        win.SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
        };

        var panel = new StackPanel { Margin = new Thickness(16) };

        panel.Children.Add(new TextBlock { Text = Loc.T("Rule name (optional):", "Nom de la règle (optionnel) :"), Margin = new Thickness(0, 0, 0, 4) });
        var nameBox = new System.Windows.Controls.TextBox { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(nameBox);

        panel.Children.Add(new TextBlock { Text = Loc.T("Time (HH:mm, 24h):", "Heure (HH:mm, 24h) :"), Margin = new Thickness(0, 0, 0, 4) });
        var timeBox = new System.Windows.Controls.TextBox { Text = "08:00", Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(timeBox);

        panel.Children.Add(new TextBlock { Text = Loc.T("Action:", "Action :"), Margin = new Thickness(0, 0, 0, 4) });
        var actionCombo = new System.Windows.Controls.ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        actionCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Switch active folder", "Changer le dossier actif"), Tag = ScheduleActionKind.SwitchActiveFolder });
        actionCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Apply scene", "Appliquer une scène"), Tag = ScheduleActionKind.ApplyScene });
        actionCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Toggle SFW mode", "Basculer le mode SFW"), Tag = ScheduleActionKind.ToggleSafeMode });
        actionCombo.SelectedIndex = 0;
        panel.Children.Add(actionCombo);

        var screenLabel = new TextBlock { Text = Loc.T("Target screen:", "Écran cible :"), Margin = new Thickness(0, 0, 0, 4) };
        panel.Children.Add(screenLabel);
        var screenCombo = new System.Windows.Controls.ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        screenCombo.Items.Add(new ComboBoxItem { Content = Loc.T("All screens", "Tous les écrans"), Tag = null });
        foreach (var mon in _wallpaperService.Monitors)
        {
            screenCombo.Items.Add(new ComboBoxItem
            {
                Content = Loc.T($"Screen {mon.Index} — {mon.DisplayName}", $"Écran {mon.Index} — {mon.DisplayName}"),
                Tag = (int?)mon.Index
            });
        }
        screenCombo.SelectedIndex = 0;
        panel.Children.Add(screenCombo);

        var targetLabel = new TextBlock { Text = Loc.T("Folder or scene name:", "Nom du dossier ou de la scène :"), Margin = new Thickness(0, 0, 0, 4) };
        panel.Children.Add(targetLabel);
        var targetBox = new System.Windows.Controls.TextBox { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(targetBox);

        var rollNowCheck = new System.Windows.Controls.CheckBox
        {
            Content = Loc.T("Roll wallpaper immediately when triggered", "Changer le fond immédiatement au déclenchement"),
            IsChecked = true,
            Margin = new Thickness(0, 0, 0, 14)
        };
        panel.Children.Add(rollNowCheck);

        void UpdateFieldStates()
        {
            var kind = actionCombo.SelectedItem is ComboBoxItem { Tag: ScheduleActionKind k } ? k : ScheduleActionKind.SwitchActiveFolder;
            bool isFolder = kind == ScheduleActionKind.SwitchActiveFolder;
            bool needsTarget = kind != ScheduleActionKind.ToggleSafeMode;

            screenCombo.IsEnabled = isFolder;
            targetBox.IsEnabled = needsTarget;
            rollNowCheck.IsEnabled = isFolder;
            targetLabel.Text = kind switch
            {
                ScheduleActionKind.SwitchActiveFolder => Loc.T("Folder name or slot (e.g. A, Night):", "Nom ou lettre du dossier (ex. A, Nuit) :"),
                ScheduleActionKind.ApplyScene => Loc.T("Scene name:", "Nom de la scène :"),
                _ => Loc.T("Target (not needed):", "Cible (non requise) :")
            };
        }
        actionCombo.SelectionChanged += (_, _) => UpdateFieldStates();
        UpdateFieldStates();

        var btns = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        var ok = new System.Windows.Controls.Button { Content = "OK", Width = 84, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = Loc.T("Cancel", "Annuler"), Width = 84, IsCancel = true };

        ScheduleRule? result = null;
        ok.Click += (_, _) =>
        {
            if (!TimeSpan.TryParseExact(timeBox.Text.Trim(), ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var ts) ||
                ts < TimeSpan.Zero || ts >= TimeSpan.FromHours(24))
            {
                MessageBox.Show(
                    Loc.T("Please enter a valid 24h time (HH:mm, e.g. 08:30 or 21:00).", "Entre une heure 24h valide (HH:mm, ex. 08:30 ou 21:00)."),
                    "Wallpaper Dream",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var kind = actionCombo.SelectedItem is ComboBoxItem { Tag: ScheduleActionKind k } ? k : ScheduleActionKind.SwitchActiveFolder;
            string target = targetBox.Text.Trim();
            if (kind != ScheduleActionKind.ToggleSafeMode && string.IsNullOrWhiteSpace(target))
            {
                MessageBox.Show(
                    Loc.T("Please enter a target folder or scene name.", "Entre le nom du dossier ou de la scène cible."),
                    "Wallpaper Dream",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            int? targetScreen = screenCombo.SelectedItem is ComboBoxItem { Tag: int sIdx } ? sIdx : null;
            result = new ScheduleRule
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = nameBox.Text.Trim(),
                Enabled = true,
                TimeOfDay = $"{ts.Hours:D2}:{ts.Minutes:D2}",
                ActionKind = kind,
                TargetScreenIndex = kind == ScheduleActionKind.SwitchActiveFolder ? targetScreen : null,
                TargetFolderOrScene = kind == ScheduleActionKind.ToggleSafeMode ? string.Empty : target,
                RollImmediately = kind == ScheduleActionKind.SwitchActiveFolder && rollNowCheck.IsChecked == true
            };
            win.DialogResult = true;
        };

        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        panel.Children.Add(btns);

        win.Content = panel;
        timeBox.Focus();
        timeBox.SelectAll();
        return win.ShowDialog() == true ? result : null;
    }
}
