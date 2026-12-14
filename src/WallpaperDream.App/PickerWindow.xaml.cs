using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace WallpaperDream.App;

public partial class PickerWindow : Window
{
    public sealed class PickerTileVm : INotifyPropertyChanged
    {
        private static readonly Brush ActiveTileBrush = CreateFrozenBrush(0x10, 0xB9, 0x81);
        private static readonly Brush KeyboardTileBrush = CreateFrozenBrush(0xF5, 0x9E, 0x0B);
        private static Brush? _defaultTileBrush;
        private static Brush DefaultTileBrush => _defaultTileBrush ??=
            (System.Windows.Application.Current?.TryFindResource("BorderBrushMain") as Brush)
            ?? CreateFrozenBrush(0x2D, 0x26, 0x45);

        private ImageSource? _thumbnail;
        private bool _loadStarted;
        private bool _isActiveWallpaper;
        private bool _isSafeWallpaper;
        private bool _isKeyboardSelected;

        public required ImageEntry Entry { get; init; }
        public int TileIndex { get; init; }
        public required int TileWidth { get; init; }
        public required int TileHeight { get; init; }
        public string FileName => Entry.FileName;
        public string ToolTipText => Loc.T(
            $"{Entry.FileName}\nFolder: {Entry.FolderName}\nPath: {Entry.FilePath}",
            $"{Entry.FileName}\nDossier : {Entry.FolderName}\nChemin : {Entry.FilePath}");

        public bool IsActiveWallpaper
        {
            get => _isActiveWallpaper;
            set
            {
                if (_isActiveWallpaper == value) return;
                _isActiveWallpaper = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActiveBadgeVisibility));
                OnPropertyChanged(nameof(TileBorderBrush));
                OnPropertyChanged(nameof(TileBorderThickness));
            }
        }

        public bool IsSafeWallpaper
        {
            get => _isSafeWallpaper;
            set
            {
                if (_isSafeWallpaper == value) return;
                _isSafeWallpaper = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SfwBadgeVisibility));
            }
        }

        public bool IsKeyboardSelected
        {
            get => _isKeyboardSelected;
            set
            {
                if (_isKeyboardSelected == value) return;
                _isKeyboardSelected = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TileBorderBrush));
                OnPropertyChanged(nameof(TileBorderThickness));
            }
        }

        public Visibility ActiveBadgeVisibility => IsActiveWallpaper ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SfwBadgeVisibility => IsSafeWallpaper ? Visibility.Visible : Visibility.Collapsed;

        public Brush TileBorderBrush => IsKeyboardSelected
            ? KeyboardTileBrush
            : IsActiveWallpaper ? ActiveTileBrush : DefaultTileBrush;

        public Thickness TileBorderThickness => IsKeyboardSelected
            ? new Thickness(2.5)
            : IsActiveWallpaper ? new Thickness(2.2) : new Thickness(1.2);

        private static Brush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public ImageSource? Thumbnail
        {
            get => _thumbnail;
            private set
            {
                _thumbnail = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void EnsureLoad(ImageProcessingService imageService, SemaphoreSlim gate, CancellationToken ct)
        {
            if (_loadStarted || ct.IsCancellationRequested) return;
            _loadStarted = true;

            _ = Task.Run(async () =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    if (ct.IsCancellationRequested) return;
                    string? thumbPath = await imageService.GetOrCreateThumbnailAsync(Entry.FilePath, 640, ct);
                    if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(thumbPath) || !File.Exists(thumbPath)) return;

                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(thumbPath, UriKind.Absolute);
                    bi.EndInit();
                    bi.Freeze();

                    if (!ct.IsCancellationRequested)
                    {
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            if (!ct.IsCancellationRequested)
                            {
                                Thumbnail = bi;
                            }
                        });
                    }
                }
                catch
                {
                }
                finally
                {
                    gate.Release();
                }
            }, ct);
        }

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class ThumbnailRowVm
    {
        public List<PickerTileVm> Tiles { get; init; } = [];
    }

    private readonly WallpaperService _wallpaperService;
    private readonly ImageProcessingService _imageService;
    private readonly FolderWatcherService _watcherService;
    private readonly ObservableCollection<ThumbnailRowVm> _rows = [];
    private readonly SemaphoreSlim _thumbGate = new(4, 4);

    private CancellationTokenSource? _loadCts;
    private IReadOnlyList<ImageEntry> _allEntries = [];
    private IReadOnlyList<ImageEntry> _filteredEntries = [];
    private int _selectedScreenIndex = 1;
    private string _selectedFolderSelector = "ALL";
    private bool _safeSelectionMode;
    private string? _customBrowseFolderPath;
    private bool _allowRealClose;
    private bool _initializing;
    private int _columnsPerRow = 1;
    private int _focusedTileIndex = -1;
    private readonly List<PickerTileVm> _flatTiles = [];

    public PickerWindow(
        WallpaperService wallpaperService,
        ImageProcessingService imageService,
        FolderWatcherService watcherService)
    {
        _initializing = true;
        InitializeComponent();
        _initializing = false;
        _wallpaperService = wallpaperService;
        _imageService = imageService;
        _watcherService = watcherService;

        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(
            new Uri("pack://application:,,,/Assets/app_icon.ico", UriKind.Absolute));

        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
        };

        ThumbRowsList.ItemsSource = _rows;
        PickerMonitorMap.MonitorSelected += idx =>
        {
            _selectedScreenIndex = idx;
            _selectedFolderSelector = "ALL";
            _customBrowseFolderPath = null;
            if (_safeSelectionMode)
            {
                SafeModeBannerText.Text = Loc.T(
                    $"SFW Mode — Screen {idx}: click an image to set it as base wallpaper.",
                    $"Mode SFW — Écran {idx} : clique sur une image pour la définir comme fond de base.");
            }
            RefreshScreenHeaderAndFolderTabs();
            ReloadImages();
        };
        PickerMonitorMap.MonitorLockToggled += idx => _wallpaperService.ToggleScreenLock(idx);

        Loc.LanguageChanged += OnLanguageChanged;

        _watcherService.FolderImagesChanged += _ =>
        {
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(ReloadImages);
            }
        };

        _wallpaperService.StateChanged += () =>
        {
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    PickerMonitorMap.UpdateMonitors(_wallpaperService.Monitors, _selectedScreenIndex, _imageService, useCardLayout: true);
                    RefreshTileBadges();
                });
            }
        };
    }

    public void OpenForScreen(int? screenIndex, string? initialFolderId = null)
    {
        _safeSelectionMode = false;
        _customBrowseFolderPath = null;
        SafeModeSelectBanner.Visibility = Visibility.Collapsed;
        Title = Loc.T("Wallpaper Dream — Quick Visual Picker", "Wallpaper Dream — Sélecteur visuel rapide");
        PickerStatusText.Text = Loc.T(
            "Left-click: apply immediately • Right-click: options • Esc: close",
            "Clic gauche : appliquer immédiatement • Clic droit : options • Échap : fermer");
        OpenInternal(screenIndex, initialFolderId);
    }

    public void OpenForSafeModeSelection(int screenIndex)
    {
        _safeSelectionMode = true;
        _customBrowseFolderPath = null;
        SafeModeSelectBanner.Visibility = Visibility.Visible;
        SafeModeBannerText.Text = Loc.T(
            $"SFW Mode — Screen {screenIndex}: click an image to set it as base wallpaper.",
            $"Mode SFW — Écran {screenIndex} : clique sur une image pour la définir comme fond de base.");
        Title = Loc.T(
            $"Wallpaper Dream — Pick Base Wallpaper (SFW Mode) — Screen {screenIndex}",
            $"Wallpaper Dream — Choisir fond de base (Mode SFW) — Écran {screenIndex}");
        PickerStatusText.Text = Loc.T(
            "Left-click thumbnail: set as SFW wallpaper • Esc: cancel",
            "Clic gauche sur une miniature : définir comme fond SFW • Échap : annuler");
        OpenInternal(screenIndex, null);
    }

    private void OnLanguageChanged()
    {
        if (!IsVisible) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_safeSelectionMode)
            {
                SafeModeBannerText.Text = Loc.T(
                    $"SFW Mode — Screen {_selectedScreenIndex}: click an image to set it as base wallpaper.",
                    $"Mode SFW — Écran {_selectedScreenIndex} : clique sur une image pour la définir comme fond de base.");
                Title = Loc.T(
                    $"Wallpaper Dream — Pick Base Wallpaper (SFW Mode) — Screen {_selectedScreenIndex}",
                    $"Wallpaper Dream — Choisir fond de base (Mode SFW) — Écran {_selectedScreenIndex}");
                PickerStatusText.Text = Loc.T(
                    "Left-click thumbnail: set as SFW wallpaper • Esc: cancel",
                    "Clic gauche sur une miniature : définir comme fond SFW • Échap : annuler");
            }
            else
            {
                Title = Loc.T("Wallpaper Dream — Quick Visual Picker", "Wallpaper Dream — Sélecteur visuel rapide");
                PickerStatusText.Text = Loc.T(
                    "Left-click: apply immediately • Right-click: options • Esc: close",
                    "Clic gauche : appliquer immédiatement • Clic droit : options • Échap : fermer");
            }
            RefreshScreenHeaderAndFolderTabs();
        });
    }

    private void OpenInternal(int? screenIndex, string? initialFolderId)
    {
        _initializing = true;
        if (screenIndex.HasValue && _wallpaperService.GetMonitor(screenIndex.Value) is not null)
        {
            _selectedScreenIndex = screenIndex.Value;
        }
        else if (_wallpaperService.Monitors.Count > 0 && _wallpaperService.GetMonitor(_selectedScreenIndex) is null)
        {
            _selectedScreenIndex = _wallpaperService.Monitors[0].Index;
        }

        _selectedFolderSelector = !string.IsNullOrWhiteSpace(initialFolderId) ? initialFolderId : "ALL";
        KeepOpenCheck.IsChecked = _wallpaperService.Config.KeepPickerOpenOnApply;
        ThumbSizeSlider.Value = Math.Clamp(_wallpaperService.Config.PickerThumbnailSize, 160, 380);
        SelectSortCombo(_wallpaperService.Config.PickerSortMode);
        _initializing = false;

        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        WindowInterop.BringToFrontReliable(hwnd);

        RefreshScreenHeaderAndFolderTabs();
        ReloadImages();
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        Loc.LanguageChanged -= OnLanguageChanged;
        ClearMemoryThumbnails();
        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            HideAndReleaseMemory();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (SearchBox.IsKeyboardFocusWithin && !string.IsNullOrEmpty(SearchBox.Text))
            {
                SearchBox.Text = string.Empty;
                e.Handled = true;
                return;
            }
            HideAndReleaseMemory();
            e.Handled = true;
            return;
        }

        if (SortCombo.IsDropDownOpen || OrientFilterCombo.IsDropDownOpen)
        {
            return;
        }

        if (SearchBox.IsKeyboardFocusWithin)
        {
            if (e.Key is Key.Down or Key.Enter)
            {
                ThumbRowsList.Focus();
                MoveTileSelection(0);
                e.Handled = true;
            }
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
                ThumbRowsList.Focus();
                MoveTileSelection(_focusedTileIndex < 0 ? 0 : _focusedTileIndex - 1);
                e.Handled = true;
                break;
            case Key.Right:
                ThumbRowsList.Focus();
                MoveTileSelection(_focusedTileIndex < 0 ? 0 : _focusedTileIndex + 1);
                e.Handled = true;
                break;
            case Key.Up:
                ThumbRowsList.Focus();
                MoveTileSelection(_focusedTileIndex < 0 ? 0 : _focusedTileIndex - _columnsPerRow);
                e.Handled = true;
                break;
            case Key.Down:
                ThumbRowsList.Focus();
                MoveTileSelection(_focusedTileIndex < 0 ? 0 : _focusedTileIndex + _columnsPerRow);
                e.Handled = true;
                break;
            case Key.Home:
                ThumbRowsList.Focus();
                MoveTileSelection(0);
                e.Handled = true;
                break;
            case Key.End:
                ThumbRowsList.Focus();
                MoveTileSelection(_flatTiles.Count - 1);
                e.Handled = true;
                break;
            case Key.Enter:
                if (_focusedTileIndex >= 0 && _focusedTileIndex < _flatTiles.Count)
                {
                    _ = ApplyTileSelectionAsync(_flatTiles[_focusedTileIndex]);
                    e.Handled = true;
                }
                break;
            case Key.Space:
                if (_focusedTileIndex >= 0 && _focusedTileIndex < _flatTiles.Count)
                {
                    OpenPreviewForTile(_flatTiles[_focusedTileIndex]);
                    e.Handled = true;
                }
                break;
        }
    }

    private void MoveTileSelection(int newIndex)
    {
        if (_flatTiles.Count == 0)
        {
            _focusedTileIndex = -1;
            return;
        }

        int clamped = Math.Clamp(newIndex, 0, _flatTiles.Count - 1);
        if (_focusedTileIndex >= 0 && _focusedTileIndex < _flatTiles.Count)
        {
            _flatTiles[_focusedTileIndex].IsKeyboardSelected = false;
        }

        _focusedTileIndex = clamped;
        _flatTiles[_focusedTileIndex].IsKeyboardSelected = true;

        int rowIndex = _focusedTileIndex / Math.Max(1, _columnsPerRow);
        if (rowIndex >= 0 && rowIndex < _rows.Count)
        {
            ThumbRowsList.ScrollIntoView(_rows[rowIndex]);
        }
    }

    private void HideAndReleaseMemory()
    {
        ClearMemoryThumbnails();
        Hide();
    }

    private void ClearMemoryThumbnails()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        _rows.Clear();
        _flatTiles.Clear();
        _focusedTileIndex = -1;
        _allEntries = [];
        _filteredEntries = [];
    }

    private void RefreshScreenHeaderAndFolderTabs()
    {
        PickerMonitorMap.UpdateMonitors(_wallpaperService.Monitors, _selectedScreenIndex, _imageService, useCardLayout: true);
        var mon = _wallpaperService.GetMonitor(_selectedScreenIndex);
        var profile = mon is null ? null : _wallpaperService.GetProfile(mon);

        if (mon is not null)
        {
            SelectedScreenLabel.Text = Loc.T($"{mon.DisplayName} (Screen {mon.Index})", $"{mon.DisplayName} (Écran {mon.Index})");
            SelectedScreenDetails.Text = $"{mon.Width}×{mon.Height} • {mon.OrientationLabel} • {profile?.FitMode}";
        }
        else
        {
            SelectedScreenLabel.Text = Loc.T("No screen detected", "Aucun écran détecté");
            SelectedScreenDetails.Text = string.Empty;
        }

        FolderTabsPanel.Children.Clear();
        AddFolderTabButton(Loc.T("All folders", "Tous les dossiers"), "ALL");

        if (profile is not null)
        {
            for (int i = 0; i < profile.Folders.Count; i++)
            {
                var folder = profile.Folders[i];
                string letter = i < 26 ? ((char)('A' + i)).ToString() : (i + 1).ToString();
                AddFolderTabButton($"{letter} — {folder.Name}", folder.Id);
            }
        }
    }

    private void AddFolderTabButton(string label, string selector)
    {
        bool isActive = string.Equals(_selectedFolderSelector, selector, StringComparison.OrdinalIgnoreCase);
        var btn = new Button
        {
            Content = label,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 6, 12, 6),
            Style = isActive ? (Style)FindResource("EmeraldButton") : (Style)FindResource(typeof(Button))
        };
        btn.Click += (_, _) =>
        {
            _customBrowseFolderPath = null;
            _selectedFolderSelector = selector;
            RefreshScreenHeaderAndFolderTabs();
            ReloadImages();
        };
        FolderTabsPanel.Children.Add(btn);
    }

    private void ReloadImages()
    {
        var sort = GetSelectedSortMode();
        if (!string.IsNullOrWhiteSpace(_customBrowseFolderPath) && Directory.Exists(_customBrowseFolderPath))
        {
            _allEntries = EnumerateCustomFolder(_customBrowseFolderPath, sort);
        }
        else
        {
            _allEntries = _wallpaperService.GetScreenImages(_selectedScreenIndex, _selectedFolderSelector, sort);
        }
        RebuildRows();
    }

    private static IReadOnlyList<ImageEntry> EnumerateCustomFolder(string dirPath, PickerSortMode sortMode)
    {
        var list = new List<ImageEntry>();
        string folderName = Path.GetFileName(dirPath.TrimEnd('\\', '/'));
        if (string.IsNullOrWhiteSpace(folderName)) folderName = dirPath;
        try
        {
            foreach (string file in Directory.EnumerateFiles(dirPath, "*.*", SearchOption.TopDirectoryOnly))
            {
                if (!ImageProcessingService.IsSupportedImage(file)) continue;
                var fi = new FileInfo(file);
                list.Add(new ImageEntry
                {
                    FilePath = fi.FullName,
                    FileName = fi.Name,
                    FolderId = "custom",
                    FolderName = folderName,
                    LastWriteTimeUtc = fi.LastWriteTimeUtc,
                    FileSize = fi.Length
                });
            }
        }
        catch
        {
        }

        return sortMode switch
        {
            PickerSortMode.NameAsc => list.OrderBy(e => e.FileName, StringComparer.OrdinalIgnoreCase).ToList(),
            PickerSortMode.Random => list.OrderBy(_ => Random.Shared.Next()).ToList(),
            _ => list.OrderByDescending(e => e.LastWriteTimeUtc).ThenBy(e => e.FileName, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    private void BrowseCustomFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = Loc.T($"Choose an image folder for Screen {_selectedScreenIndex}", $"Choisir un dossier d'images pour Écran {_selectedScreenIndex}")
        };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            _customBrowseFolderPath = dlg.FolderName;
            ReloadImages();
        }
    }

    private void CancelSafeSelect_Click(object sender, RoutedEventArgs e)
    {
        HideAndReleaseMemory();
    }

    private void RebuildRows()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();

        _rows.Clear();
        _flatTiles.Clear();
        _focusedTileIndex = -1;

        var activeMon = _wallpaperService.GetMonitor(_selectedScreenIndex);
        var activeProfile = activeMon is null ? null : _wallpaperService.GetProfile(activeMon);
        var orientFilter = GetSelectedOrientationFilter();

        IReadOnlyList<ImageEntry> orientFiltered = orientFilter != OrientationFilter.All && activeMon is not null
            ? WallpaperService.FilterByOrientation(_allEntries, activeMon, orientFilter)
            : _allEntries;

        string query = (SearchBox.Text ?? string.Empty).Trim();
        var filtered = string.IsNullOrEmpty(query)
            ? orientFiltered
            : orientFiltered.Where(e => e.FileName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        _filteredEntries = filtered;
        CountText.Text = Loc.T($"{filtered.Count} image(s)", $"{filtered.Count} image(s)");

        int tileW = Math.Clamp((int)ThumbSizeSlider.Value, 160, 380);
        double aspect = activeMon?.Orientation == OrientationKind.Portrait ? 1.15 : 0.68;
        int tileH = (int)(tileW * aspect) + 26;
        double availableW = Math.Max(300, ThumbRowsList.ActualWidth - 36);
        int cols = Math.Max(1, (int)(availableW / (tileW + 14)));
        _columnsPerRow = cols;

        string? currentWall = activeMon?.CurrentWallpaperPath;
        string? safeWall = activeProfile?.SafeWallpaperPath;

        for (int i = 0; i < filtered.Count; i += cols)
        {
            var rowTiles = new List<PickerTileVm>(cols);
            for (int j = 0; j < cols && (i + j) < filtered.Count; j++)
            {
                int tileIndex = i + j;
                var entry = filtered[tileIndex];
                var vm = new PickerTileVm
                {
                    Entry = entry,
                    TileIndex = tileIndex,
                    TileWidth = tileW,
                    TileHeight = tileH,
                    IsActiveWallpaper = !string.IsNullOrWhiteSpace(currentWall) &&
                                        string.Equals(entry.FilePath, currentWall, StringComparison.OrdinalIgnoreCase),
                    IsSafeWallpaper = !string.IsNullOrWhiteSpace(safeWall) &&
                                      string.Equals(entry.FilePath, safeWall, StringComparison.OrdinalIgnoreCase)
                };
                rowTiles.Add(vm);
                _flatTiles.Add(vm);
            }
            _rows.Add(new ThumbnailRowVm { Tiles = rowTiles });
        }
    }

    private void RefreshTileBadges()
    {
        var mon = _wallpaperService.GetMonitor(_selectedScreenIndex);
        var prof = mon is null ? null : _wallpaperService.GetProfile(mon);
        string? currentWall = mon?.CurrentWallpaperPath;
        string? safeWall = prof?.SafeWallpaperPath;

        foreach (var tile in _flatTiles)
        {
            tile.IsActiveWallpaper = !string.IsNullOrWhiteSpace(currentWall) &&
                                     string.Equals(tile.Entry.FilePath, currentWall, StringComparison.OrdinalIgnoreCase);
            tile.IsSafeWallpaper = !string.IsNullOrWhiteSpace(safeWall) &&
                                   string.Equals(tile.Entry.FilePath, safeWall, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void TileBorder_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PickerTileVm vm } && _loadCts is not null)
        {
            vm.EnsureLoad(_imageService, _thumbGate, _loadCts.Token);
        }
    }

    private async void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && IsInsideButton(dep)) return;
        if (sender is not FrameworkElement { DataContext: PickerTileVm vm }) return;

        await ApplyTileSelectionAsync(vm);
    }

    private async Task ApplyTileSelectionAsync(PickerTileVm vm)
    {
        if (_safeSelectionMode)
        {
            var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
            if (prof is not null)
            {
                prof.SafeWallpaperPath = vm.Entry.FilePath;
                _wallpaperService.SaveConfig();
            }
            HideAndReleaseMemory();
            return;
        }

        await ApplyAndMaybeCloseAsync(_selectedScreenIndex, vm.Entry.FilePath);
    }

    private void Tile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle &&
            sender is FrameworkElement { DataContext: PickerTileVm vm })
        {
            e.Handled = true;
            OpenPreviewForTile(vm);
        }
    }

    private void PreviewTile_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: PickerTileVm vm })
        {
            OpenPreviewForTile(vm);
        }
    }

    private void OpenPreviewForTile(PickerTileVm vm)
    {
        var paths = _filteredEntries.Select(x => x.FilePath).ToList();
        int idx = paths.FindIndex(p => string.Equals(p, vm.Entry.FilePath, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            paths = [vm.Entry.FilePath];
            idx = 0;
        }

        if (_safeSelectionMode)
        {
            ImagePreviewWindow.ShowGallery(
                this,
                paths,
                idx,
                Loc.T($"🛡️ Pick as SFW wallpaper (Screen {_selectedScreenIndex})", $"🛡️ Choisir comme fond SFW (Écran {_selectedScreenIndex})"),
                path =>
                {
                    var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
                    if (prof is not null)
                    {
                        prof.SafeWallpaperPath = path;
                        _wallpaperService.SaveConfig();
                    }
                    HideAndReleaseMemory();
                    return Task.CompletedTask;
                });
        }
        else
        {
            ImagePreviewWindow.ShowGallery(
                this,
                paths,
                idx,
                Loc.T($"✅ Apply to Screen {_selectedScreenIndex}", $"✅ Appliquer sur Écran {_selectedScreenIndex}"),
                path => ApplyAndMaybeCloseAsync(_selectedScreenIndex, path));
        }
    }

    private static bool IsInsideButton(DependencyObject current)
    {
        while (current is not null)
        {
            if (current is Button) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private void Tile_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PickerTileVm vm } fe) return;

        var cm = new ContextMenu();
        var zoomItem = new MenuItem { Header = Loc.T("🔍 Enlarge preview (Zoom)", "🔍 Agrandir l'aperçu (Zoom)") };
        zoomItem.Click += (_, _) => OpenPreviewForTile(vm);
        cm.Items.Add(zoomItem);
        cm.Items.Add(new Separator());

        foreach (var mon in _wallpaperService.Monitors)
        {
            int targetIdx = mon.Index;
            var mi = new MenuItem { Header = Loc.T($"Apply to Screen {targetIdx} ({mon.DisplayName})", $"Appliquer sur Écran {targetIdx} ({mon.DisplayName})") };
            mi.Click += async (_, _) => await ApplyAndMaybeCloseAsync(targetIdx, vm.Entry.FilePath);
            cm.Items.Add(mi);
        }

        cm.Items.Add(new Separator());

        var setSafe = new MenuItem { Header = Loc.T($"🛡️ Set as SFW wallpaper (Screen {_selectedScreenIndex})", $"🛡️ Définir comme fond SFW (Écran {_selectedScreenIndex})") };
        setSafe.Click += (_, _) =>
        {
            var prof = _wallpaperService.GetProfile(_selectedScreenIndex);
            if (prof is null) return;
            prof.SafeWallpaperPath = vm.Entry.FilePath;
            _wallpaperService.SaveConfig();
            RefreshTileBadges();
            PickerStatusText.Text = Loc.T(
                $"SFW wallpaper saved for Screen {_selectedScreenIndex}: {vm.Entry.FileName}",
                $"Fond SFW enregistré pour Écran {_selectedScreenIndex} : {vm.Entry.FileName}");
        };
        cm.Items.Add(setSafe);

        cm.Items.Add(new Separator());

        var reveal = new MenuItem { Header = Loc.T("Show in File Explorer", "Ouvrir dans l'Explorateur") };
        reveal.Click += (_, _) =>
        {
            try
            {
                Process.Start("explorer.exe", $"/select,\"{vm.Entry.FilePath}\"");
            }
            catch
            {
            }
        };
        cm.Items.Add(reveal);

        var copyPath = new MenuItem { Header = Loc.T("Copy Path", "Copier le chemin") };
        copyPath.Click += (_, _) => Clipboard.SetText(vm.Entry.FilePath);
        cm.Items.Add(copyPath);

        fe.ContextMenu = cm;
        cm.IsOpen = true;
    }

    private async Task ApplyAndMaybeCloseAsync(int screenIndex, string filePath)
    {
        PickerStatusText.Text = Loc.T(
            $"Applying to Screen {screenIndex}: {Path.GetFileName(filePath)}...",
            $"Application sur Écran {screenIndex} : {Path.GetFileName(filePath)}...");
        bool ok = await _wallpaperService.ApplyWallpaperAsync(screenIndex, filePath);
        PickerStatusText.Text = ok
            ? Loc.T($"Applied to Screen {screenIndex}: {Path.GetFileName(filePath)}", $"Appliqué sur Écran {screenIndex} : {Path.GetFileName(filePath)}")
            : Loc.T($"Failed to apply to Screen {screenIndex}.", $"Échec de l'application sur Écran {screenIndex}.");

        if (ok)
        {
            if (!_wallpaperService.Config.KeepPickerOpenOnApply)
            {
                HideAndReleaseMemory();
            }
            else
            {
                RefreshTileBadges();
            }
        }
    }

    private async void RandomHere_Click(object sender, RoutedEventArgs e)
    {
        string? applied = await _wallpaperService.RandomScreenAsync(_selectedScreenIndex, _selectedFolderSelector);
        if (applied is not null)
        {
            PickerStatusText.Text = Loc.T(
                $"Random Screen {_selectedScreenIndex}: {Path.GetFileName(applied)}",
                $"Aléatoire Écran {_selectedScreenIndex} : {Path.GetFileName(applied)}");
        }
    }

    private async void PrevHere_Click(object sender, RoutedEventArgs e)
    {
        string? applied = await _wallpaperService.PreviousWallpaperAsync(_selectedScreenIndex);
        if (applied is not null)
        {
            PickerStatusText.Text = Loc.T(
                $"Previous Screen {_selectedScreenIndex}: {Path.GetFileName(applied)}",
                $"Précédent Écran {_selectedScreenIndex} : {Path.GetFileName(applied)}");
        }
    }

    private async void NextHere_Click(object sender, RoutedEventArgs e)
    {
        string? applied = await _wallpaperService.NextWallpaperAsync(_selectedScreenIndex);
        if (applied is not null)
        {
            PickerStatusText.Text = Loc.T(
                $"Next Screen {_selectedScreenIndex}: {Path.GetFileName(applied)}",
                $"Suivant Écran {_selectedScreenIndex} : {Path.GetFileName(applied)}");
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_initializing) return;
        RebuildRows();
    }

    private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _wallpaperService.Config.PickerSortMode = GetSelectedSortMode();
        _wallpaperService.SaveUiPreferences();
        ReloadImages();
    }

    private void OrientFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        RebuildRows();
    }

    private void ThumbSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        _wallpaperService.Config.PickerThumbnailSize = (int)e.NewValue;
        RebuildRows();
        if (!ThumbSizeSlider.IsMouseCaptureWithin)
        {
            _wallpaperService.SaveUiPreferences();
        }
    }

    private void ThumbSizeSlider_CommitSave(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _wallpaperService.Config.PickerThumbnailSize = (int)ThumbSizeSlider.Value;
        _wallpaperService.SaveUiPreferences();
    }

    private void ThumbRowsList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible && Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 20)
        {
            RebuildRows();
        }
    }

    private void KeepOpenCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _wallpaperService.Config.KeepPickerOpenOnApply = KeepOpenCheck.IsChecked == true;
        _wallpaperService.SaveUiPreferences();
    }

    private OrientationFilter GetSelectedOrientationFilter()
    {
        if (OrientFilterCombo?.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<OrientationFilter>(item.Tag?.ToString(), out var filter))
        {
            return filter;
        }
        return OrientationFilter.All;
    }

    private PickerSortMode GetSelectedSortMode()
    {
        if (SortCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<PickerSortMode>(item.Tag?.ToString(), out var mode))
        {
            return mode;
        }
        return PickerSortMode.DateDesc;
    }

    private void SelectSortCombo(PickerSortMode mode)
    {
        foreach (ComboBoxItem item in SortCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), mode.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                SortCombo.SelectedItem = item;
                return;
            }
        }
        SortCombo.SelectedIndex = 0;
    }
}
