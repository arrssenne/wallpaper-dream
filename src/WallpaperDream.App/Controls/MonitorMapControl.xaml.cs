using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;

namespace WallpaperDream.App.Controls;

public partial class MonitorMapControl : System.Windows.Controls.UserControl
{
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private ImageProcessingService? _imageService;
    private int _selectedIndex = 1;
    private bool _useCardLayout = true;
    private CancellationTokenSource? _renderCts;
    private readonly Dictionary<int, (Border Card, Border Badge, Border? HeaderBorder)> _visualsByMonitor = new();

    private static readonly SolidColorBrush AbyssalHeaderBrush = CreateFrozenBrush(255, 0x14, 0x0B, 0x26);
    private static readonly SolidColorBrush AbyssalImageBgBrush = CreateFrozenBrush(255, 0x07, 0x04, 0x0D);
    private static readonly SolidColorBrush AbyssalSelectedRuleBrush = CreateFrozenBrush(255, 0x10, 0xB9, 0x81);
    private static readonly SolidColorBrush AbyssalNormalRuleBrush = CreateFrozenBrush(255, 0x93, 0x33, 0xEA);
    private static readonly SolidColorBrush AbyssalButtonBgBrush = CreateFrozenBrush(230, 0x0B, 0x06, 0x16);

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private bool IsLcarsTheme() => TryFindResource("LcarsChromeVisibility") is Visibility v && v == Visibility.Visible;

    private bool IsAbyssalTheme() => TryFindResource("AbyssalChromeVisibility") is Visibility v && v == Visibility.Visible;

    private (bool IsLcars, bool IsAbyssal, Brush SelectedBorderBrush, Brush NormalBorderBrush, Brush BadgeEmerald, Brush BadgeViolet) ResolveThemeBrushes()
    {
        bool isLcars = IsLcarsTheme();
        bool isAbyssal = !isLcars && IsAbyssalTheme();
        var selectedBorderBrush = (Brush)FindResource("EmeraldBrush");
        var normalBorderBrush = (Brush)FindResource("VioletBrush");
        var badgeEmerald = (isLcars || isAbyssal) ? selectedBorderBrush : (Brush)FindResource("EmeraldDarkBrush");
        var badgeViolet = isLcars ? normalBorderBrush : (Brush)FindResource("VioletDarkBrush");
        return (isLcars, isAbyssal, selectedBorderBrush, normalBorderBrush, badgeEmerald, badgeViolet);
    }

    public event Action<int>? MonitorSelected;
    public event Action<int>? MonitorLockToggled;
    public event Action<int, string>? FileDroppedOnMonitor;
    public event Action<int, string>? MonitorActionRequested;

    public bool UseCardLayout
    {
        get => _useCardLayout;
        set
        {
            if (_useCardLayout == value) return;
            _useCardLayout = value;
            RenderMap();
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            _selectedIndex = value;
            if (_visualsByMonitor.Count > 0)
            {
                UpdateSelectionVisuals();
            }
            else
            {
                RenderMap();
            }
        }
    }

    public MonitorMapControl()
    {
        InitializeComponent();
    }

    public void UpdateMonitors(
        IReadOnlyList<MonitorInfo> monitors,
        int selectedIndex,
        ImageProcessingService? imageService,
        bool? useCardLayout = null)
    {
        _monitors = monitors;
        _selectedIndex = selectedIndex;
        _imageService = imageService;
        if (useCardLayout.HasValue)
        {
            _useCardLayout = useCardLayout.Value;
        }
        RenderMap();
    }

    private void MapCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_useCardLayout)
        {
            RenderPhysicalMap();
        }
    }

    private void RenderMap()
    {
        if (_useCardLayout)
        {
            CardsHost.Visibility = Visibility.Visible;
            MapCanvas.Visibility = Visibility.Collapsed;
            RenderCardsLayout();
        }
        else
        {
            CardsHost.Visibility = Visibility.Collapsed;
            MapCanvas.Visibility = Visibility.Visible;
            RenderPhysicalMap();
        }
    }

    private void RenderCardsLayout()
    {
        _renderCts?.Cancel();
        _renderCts?.Dispose();
        _renderCts = new CancellationTokenSource();
        var ct = _renderCts.Token;

        CardsHost.Children.Clear();
        MapCanvas.Children.Clear();
        _visualsByMonitor.Clear();
        if (_monitors.Count == 0) return;

        var (isLcars, isAbyssal, selectedBorderBrush, normalBorderBrush, badgeEmerald, badgeViolet) = ResolveThemeBrushes();
        var cardBg = isLcars ? Brushes.Black : (Brush)FindResource("BgCardBrush");
        var mutedBrush = (Brush)FindResource("TextMutedBrush");
        var headerBg = isLcars
            ? Brushes.Black
            : isAbyssal
                ? AbyssalHeaderBrush
                : new SolidColorBrush(Color.FromRgb(24, 18, 39));
        var imageBg = isLcars
            ? Brushes.Black
            : isAbyssal
                ? AbyssalImageBgBrush
                : new SolidColorBrush(Color.FromRgb(9, 7, 15));

        System.Windows.Controls.Panel container;
        bool fixedCardWidth = _monitors.Count > 4;
        if (fixedCardWidth)
        {
            container = new StackPanel { Orientation = Orientation.Horizontal };
        }
        else
        {
            container = new UniformGrid { Rows = 1, Columns = _monitors.Count };
        }

        foreach (var mon in _monitors)
        {
            bool isSelected = mon.Index == _selectedIndex;
            int monIdx = mon.Index;

            string? thumbSource = !string.IsNullOrWhiteSpace(mon.WindowsWallpaperPath) && File.Exists(mon.WindowsWallpaperPath)
                ? mon.WindowsWallpaperPath
                : mon.CurrentWallpaperPath;
            string? zoomTarget = !string.IsNullOrWhiteSpace(mon.CurrentWallpaperPath) && File.Exists(mon.CurrentWallpaperPath)
                ? mon.CurrentWallpaperPath
                : thumbSource;

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top bar above the image so badge, lock & loupe never obscure the wallpaper
            var headerDock = new DockPanel { LastChildFill = true };
            if (!string.IsNullOrWhiteSpace(zoomTarget) && File.Exists(zoomTarget))
            {
                var zoomBtn = CreateZoomButton(zoomTarget, normalBorderBrush, isLcars, isAbyssal, 26, new Thickness(4, 0, 0, 0));
                DockPanel.SetDock(zoomBtn, Dock.Right);
                headerDock.Children.Add(zoomBtn);
            }

            var lockBtn = CreateLockButton(mon, normalBorderBrush, isLcars, isAbyssal, 26, new Thickness(6, 0, 0, 0));
            DockPanel.SetDock(lockBtn, Dock.Right);
            headerDock.Children.Add(lockBtn);

            var leftInfo = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };

            var badge = CreateMonitorBadge(mon, isSelected, badgeEmerald, badgeViolet, isLcars, isAbyssal);
            leftInfo.Children.Add(badge);

            leftInfo.Children.Add(new TextBlock
            {
                Text = $"{mon.Width}×{mon.Height} • {mon.OrientationLabel}",
                FontSize = 11.5,
                Foreground = mutedBrush,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(8, 0, 0, 0)
            });

            headerDock.Children.Add(leftInfo);

            var headerBorder = new Border
            {
                Background = headerBg,
                BorderBrush = isLcars
                    ? (isSelected ? selectedBorderBrush : normalBorderBrush)
                    : isAbyssal
                        ? (isSelected ? AbyssalSelectedRuleBrush : AbyssalNormalRuleBrush)
                        : null,
                BorderThickness = (isLcars || isAbyssal) ? new Thickness(0, 0, 0, 2) : new Thickness(0),
                Padding = new Thickness(8, 5, 8, 5),
                Child = headerDock
            };
            Grid.SetRow(headerBorder, 0);
            cardGrid.Children.Add(headerBorder);

            var previewImg = new Image
            {
                Stretch = Stretch.Uniform,
                Margin = new Thickness(4),
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(previewImg, BitmapScalingMode.HighQuality);

            var imageHost = new Border
            {
                Background = imageBg,
                ClipToBounds = true,
                Child = previewImg
            };
            Grid.SetRow(imageHost, 1);
            cardGrid.Children.Add(imageHost);

            var card = new Border
            {
                Background = cardBg,
                BorderBrush = isSelected ? selectedBorderBrush : normalBorderBrush,
                BorderThickness = new Thickness(isSelected ? 2.5 : 1.2),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(5, 0, 5, 0),
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                ToolTip = BuildMonitorToolTip(mon),
                Child = cardGrid
            };
            if (fixedCardWidth)
            {
                card.Width = 280;
            }

            card.MouseLeftButtonUp += (_, _) =>
            {
                _selectedIndex = monIdx;
                UpdateSelectionVisuals();
                MonitorSelected?.Invoke(monIdx);
            };
            AttachCardDragDropAndMenu(card, mon, selectedBorderBrush);

            _visualsByMonitor[monIdx] = (card, badge, headerBorder);
            container.Children.Add(card);

            if (!string.IsNullOrWhiteSpace(thumbSource) && File.Exists(thumbSource))
            {
                _ = LoadMonitorThumbnailAsync(thumbSource, previewImg, ct);
            }
        }

        if (fixedCardWidth)
        {
            var scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = container
            };
            CardsHost.Children.Add(scroller);
        }
        else
        {
            CardsHost.Children.Add(container);
        }
    }

    private void RenderPhysicalMap()
    {
        _renderCts?.Cancel();
        _renderCts?.Dispose();
        _renderCts = new CancellationTokenSource();
        var ct = _renderCts.Token;

        CardsHost.Children.Clear();
        MapCanvas.Children.Clear();
        _visualsByMonitor.Clear();
        if (_monitors.Count == 0) return;

        double canvasW = MapCanvas.ActualWidth;
        double canvasH = MapCanvas.ActualHeight;
        if (canvasW < 40 || canvasH < 40) return;

        int minX = _monitors.Min(m => m.X);
        int minY = _monitors.Min(m => m.Y);
        int maxX = _monitors.Max(m => m.X + m.Width);
        int maxY = _monitors.Max(m => m.Y + m.Height);

        double totalW = Math.Max(1, maxX - minX);
        double totalH = Math.Max(1, maxY - minY);

        double pad = 8;
        double scale = Math.Min((canvasW - 2 * pad) / totalW, (canvasH - 2 * pad) / totalH);
        double drawnW = totalW * scale;
        double drawnH = totalH * scale;
        double offsetX = (canvasW - drawnW) / 2.0;
        double offsetY = (canvasH - drawnH) / 2.0;

        var (isLcars, isAbyssal, selectedBorderBrush, normalBorderBrush, badgeEmerald, badgeViolet) = ResolveThemeBrushes();
        var cardBg = isLcars
            ? Brushes.Black
            : isAbyssal
                ? AbyssalImageBgBrush
                : (Brush)FindResource("BgCardBrush");

        foreach (var mon in _monitors)
        {
            double x = offsetX + (mon.X - minX) * scale;
            double y = offsetY + (mon.Y - minY) * scale;
            double w = Math.Max(42, mon.Width * scale - 4);
            double h = Math.Max(34, mon.Height * scale - 4);
            bool isSelected = mon.Index == _selectedIndex;

            string? thumbSource = !string.IsNullOrWhiteSpace(mon.WindowsWallpaperPath) && File.Exists(mon.WindowsWallpaperPath)
                ? mon.WindowsWallpaperPath
                : mon.CurrentWallpaperPath;
            string? zoomTarget = !string.IsNullOrWhiteSpace(mon.CurrentWallpaperPath) && File.Exists(mon.CurrentWallpaperPath)
                ? mon.CurrentWallpaperPath
                : thumbSource;

            var grid = new Grid();

            var previewImg = new Image
            {
                Stretch = Stretch.UniformToFill,
                Opacity = 0.85
            };
            grid.Children.Add(previewImg);

            var overlay = new Border
            {
                Background = isLcars
                    ? new SolidColorBrush(Color.FromArgb(145, 0, 0, 0))
                    : isAbyssal
                        ? new SolidColorBrush(Color.FromArgb(140, 0x14, 0x0B, 0x26))
                        : new SolidColorBrush(Color.FromArgb(130, 17, 14, 26))
            };
            grid.Children.Add(overlay);

            var infoStack = new StackPanel
            {
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(4)
            };

            var badge = CreateMonitorBadge(mon, isSelected, badgeEmerald, badgeViolet, isLcars, isAbyssal);
            infoStack.Children.Add(badge);

            infoStack.Children.Add(new TextBlock
            {
                Text = $"{mon.Width}×{mon.Height}",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0)
            });

            infoStack.Children.Add(new TextBlock
            {
                Text = mon.OrientationLabel,
                FontSize = 10,
                Foreground = (Brush)FindResource("TextMutedBrush"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });

            var fitBox = new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                Margin = new Thickness(4),
                Child = infoStack
            };
            grid.Children.Add(fitBox);

            var topRightButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = System.Windows.VerticalAlignment.Top,
                Margin = new Thickness(4)
            };
            topRightButtons.Children.Add(CreateLockButton(mon, normalBorderBrush, isLcars, isAbyssal, 24, new Thickness(0)));

            if (!string.IsNullOrWhiteSpace(zoomTarget) && File.Exists(zoomTarget))
            {
                topRightButtons.Children.Add(CreateZoomButton(zoomTarget, normalBorderBrush, isLcars, isAbyssal, 24, new Thickness(4, 0, 0, 0)));
            }
            grid.Children.Add(topRightButtons);

            int monIdx = mon.Index;
            var card = new Border
            {
                Width = w,
                Height = h,
                Background = cardBg,
                BorderBrush = isSelected ? selectedBorderBrush : normalBorderBrush,
                BorderThickness = new Thickness(isSelected ? 2.5 : 1.2),
                CornerRadius = new CornerRadius(6),
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                ToolTip = BuildMonitorToolTip(mon),
                Child = grid
            };

            card.MouseLeftButtonUp += (_, _) =>
            {
                _selectedIndex = monIdx;
                UpdateSelectionVisuals();
                MonitorSelected?.Invoke(monIdx);
            };
            AttachCardDragDropAndMenu(card, mon, selectedBorderBrush);

            _visualsByMonitor[monIdx] = (card, badge, null);
            Canvas.SetLeft(card, x);
            Canvas.SetTop(card, y);
            MapCanvas.Children.Add(card);

            if (!string.IsNullOrWhiteSpace(thumbSource) && File.Exists(thumbSource))
            {
                _ = LoadMonitorThumbnailAsync(thumbSource, previewImg, ct);
            }
        }
    }

    private void AttachCardDragDropAndMenu(Border card, MonitorInfo mon, Brush emeraldBrush)
    {
        card.AllowDrop = true;
        card.PreviewDragOver += (_, ev) =>
        {
            string? file = GetFirstSupportedDroppedFile(ev.Data);
            if (file is not null)
            {
                ev.Effects = System.Windows.DragDropEffects.Copy;
                card.BorderBrush = emeraldBrush;
                card.BorderThickness = new Thickness(3);
            }
            else
            {
                ev.Effects = System.Windows.DragDropEffects.None;
            }
            ev.Handled = true;
        };
        card.DragLeave += (_, _) => UpdateSelectionVisuals();
        card.Drop += (_, ev) =>
        {
            string? file = GetFirstSupportedDroppedFile(ev.Data);
            UpdateSelectionVisuals();
            if (file is not null)
            {
                ev.Handled = true;
                FileDroppedOnMonitor?.Invoke(mon.Index, file);
            }
        };

        var cm = new System.Windows.Controls.ContextMenu();
        card.ContextMenu = cm;
        card.ContextMenuOpening += (_, _) => PopulateMonitorContextMenu(cm, mon);
    }

    private void PopulateMonitorContextMenu(System.Windows.Controls.ContextMenu cm, MonitorInfo mon)
    {
        cm.Items.Clear();
        int monIdx = mon.Index;

        void AddItem(string header, string actionKey, bool isEnabled = true)
        {
            var mi = new System.Windows.Controls.MenuItem
            {
                Header = header,
                IsEnabled = isEnabled
            };
            mi.Click += (_, _) => MonitorActionRequested?.Invoke(monIdx, actionKey);
            cm.Items.Add(mi);
        }

        AddItem(Loc.T("🎲 Random (active folder)", "🎲 Aléatoire (dossier actif)"), "random");
        AddItem(Loc.T("⏮ Previous wallpaper", "⏮ Fond précédent"), "prev");
        AddItem(Loc.T("⏭ Next wallpaper", "⏭ Fond suivant"), "next");
        cm.Items.Add(new System.Windows.Controls.Separator());
        AddItem(Loc.T("🖼️ Open Quick Picker", "🖼️ Ouvrir le sélecteur rapide"), "picker");
        AddItem(Loc.T("🛡️ SFW wallpaper (this screen)", "🛡️ Fond SFW (cet écran)"), "sfw");
        AddItem(
            mon.IsLocked
                ? Loc.T("🔓 Unlock this screen", "🔓 Déverrouiller cet écran")
                : Loc.T("🔒 Lock this screen", "🔒 Verrouiller cet écran"),
            "lock");
        cm.Items.Add(new System.Windows.Controls.Separator());
        bool hasCurrent = !string.IsNullOrWhiteSpace(mon.CurrentWallpaperPath) && File.Exists(mon.CurrentWallpaperPath);
        AddItem(Loc.T("📂 Open current image in Explorer", "📂 Ouvrir l'image actuelle dans l'Explorateur"), "explorer", hasCurrent);
    }

    private static string? GetFirstSupportedDroppedFile(System.Windows.IDataObject data)
    {
        if (!data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return null;
        if (data.GetData(System.Windows.DataFormats.FileDrop) is not string[] files) return null;
        return files.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f) && File.Exists(f) && ImageProcessingService.IsSupportedImage(f));
    }

    private static Border CreateMonitorBadge(
        MonitorInfo mon,
        bool isSelected,
        Brush badgeEmerald,
        Brush badgeViolet,
        bool isLcars,
        bool isAbyssal)
    {
        return new Border
        {
            Background = isSelected ? badgeEmerald : badgeViolet,
            CornerRadius = new CornerRadius((isLcars || isAbyssal) ? 12 : 10),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = mon.IsPrimary
                    ? Loc.T($"Screen {mon.Index} ★", $"Écran {mon.Index} ★")
                    : Loc.T($"Screen {mon.Index}", $"Écran {mon.Index}"),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = isLcars ? Brushes.Black : Brushes.White
            }
        };
    }

    private System.Windows.Controls.Button CreateZoomButton(
        string zoomTarget,
        Brush normalBorderBrush,
        bool isLcars,
        bool isAbyssal,
        double width,
        Thickness margin)
    {
        var zoomBtn = new System.Windows.Controls.Button
        {
            Content = "🔍",
            Width = width,
            Height = 22,
            Padding = new Thickness(0),
            FontSize = 11,
            Margin = margin,
            Background = isLcars
                ? Brushes.Black
                : isAbyssal
                    ? AbyssalButtonBgBrush
                    : new SolidColorBrush(Color.FromArgb(200, 17, 14, 26)),
            Foreground = isLcars ? normalBorderBrush : Brushes.White,
            BorderBrush = isAbyssal ? AbyssalSelectedRuleBrush : normalBorderBrush,
            ToolTip = Loc.T("Enlarge current wallpaper on this screen", "Agrandir le fond actuel de cet écran")
        };
        zoomBtn.Click += (_, ev) =>
        {
            ev.Handled = true;
            ImagePreviewWindow.ShowSingle(Window.GetWindow(this), zoomTarget);
        };
        return zoomBtn;
    }

    private System.Windows.Controls.Button CreateLockButton(
        MonitorInfo mon,
        Brush normalBorderBrush,
        bool isLcars,
        bool isAbyssal,
        double width,
        Thickness margin)
    {
        int monIdx = mon.Index;
        bool isLocked = mon.IsLocked;
        var lockBtn = new System.Windows.Controls.Button
        {
            Content = isLocked ? "🔒" : "🔓",
            Width = width,
            Height = 22,
            Padding = new Thickness(0),
            FontSize = 11,
            Margin = margin,
            Background = isLocked
                ? new SolidColorBrush(Color.FromArgb(225, 66, 46, 16))
                : (isLcars
                    ? Brushes.Black
                    : isAbyssal
                        ? AbyssalButtonBgBrush
                        : new SolidColorBrush(Color.FromArgb(200, 17, 14, 26))),
            Foreground = isLocked
                ? new SolidColorBrush(Color.FromRgb(255, 210, 120))
                : Brushes.White,
            BorderBrush = isLocked
                ? new SolidColorBrush(Color.FromRgb(245, 158, 11))
                : (isAbyssal ? AbyssalNormalRuleBrush : normalBorderBrush),
            ToolTip = isLocked
                ? Loc.T(
                    "Screen locked (skipped by global random & timer) — click to unlock",
                    "Écran verrouillé (ignoré par l'aléatoire global & minuterie) — cliquer pour déverrouiller")
                : Loc.T(
                    "Lock this screen (skip global random & timer)",
                    "Verrouiller cet écran (ignorer l'aléatoire global & minuterie)")
        };
        lockBtn.Click += (_, ev) =>
        {
            ev.Handled = true;
            MonitorLockToggled?.Invoke(monIdx);
        };
        return lockBtn;
    }

    private static string BuildMonitorToolTip(MonitorInfo mon)
    {
        string lockState = mon.IsLocked
            ? $"\n🔒 {Loc.T("Locked (skipped by global random & timer)", "Verrouillé (ignoré par l'aléatoire global & minuterie)")}"
            : string.Empty;
        return $"{mon.DisplayName} ({mon.GdiName}) — {mon.Width}×{mon.Height}\n{mon.CurrentWallpaperPath ?? Loc.T("No wallpaper detected", "Aucun fond détecté")}{lockState}";
    }

    private void UpdateSelectionVisuals()
    {
        var (isLcars, isAbyssal, selectedBorderBrush, normalBorderBrush, badgeEmerald, badgeViolet) = ResolveThemeBrushes();
        var badgeForeground = isLcars ? Brushes.Black : Brushes.White;

        foreach (var (monIdx, (card, badge, headerBorder)) in _visualsByMonitor)
        {
            bool isSelected = monIdx == _selectedIndex;
            card.BorderBrush = isSelected ? selectedBorderBrush : normalBorderBrush;
            card.BorderThickness = new Thickness(isSelected ? 2.5 : 1.2);
            badge.Background = isSelected ? badgeEmerald : badgeViolet;
            if (badge.Child is TextBlock tb)
            {
                tb.Foreground = badgeForeground;
                tb.FontWeight = FontWeights.Bold;
            }
            if (headerBorder is not null)
            {
                if (isLcars)
                {
                    headerBorder.BorderBrush = isSelected ? selectedBorderBrush : normalBorderBrush;
                }
                else if (isAbyssal)
                {
                    headerBorder.BorderBrush = isSelected ? AbyssalSelectedRuleBrush : AbyssalNormalRuleBrush;
                }
            }
        }
    }

    private async Task LoadMonitorThumbnailAsync(string path, Image targetImage, CancellationToken ct)
    {
        try
        {
            string? thumbPath = _imageService is not null
                ? await _imageService.GetOrCreateThumbnailAsync(path, 640, ct)
                : path;

            if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(thumbPath) || !File.Exists(thumbPath))
            {
                return;
            }

            var bmp = await Task.Run(() =>
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(thumbPath, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }, ct);

            if (!ct.IsCancellationRequested)
            {
                targetImage.Source = bmp;
            }
        }
        catch
        {
        }
    }
}
