using System.IO;
using System.Windows;
using System.Windows.Controls;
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

namespace WallpaperDream.App.Controls;

public partial class MonitorMapControl : System.Windows.Controls.UserControl
{
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private ImageProcessingService? _imageService;
    private int _selectedIndex = 1;
    private CancellationTokenSource? _renderCts;

    public event Action<int>? MonitorSelected;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            _selectedIndex = value;
            RenderMap();
        }
    }

    public MonitorMapControl()
    {
        InitializeComponent();
    }

    public void UpdateMonitors(IReadOnlyList<MonitorInfo> monitors, int selectedIndex, ImageProcessingService? imageService)
    {
        _monitors = monitors;
        _selectedIndex = selectedIndex;
        _imageService = imageService;
        RenderMap();
    }

    private void MapCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderMap();
    }

    private void RenderMap()
    {
        _renderCts?.Cancel();
        _renderCts?.Dispose();
        _renderCts = new CancellationTokenSource();
        var ct = _renderCts.Token;

        MapCanvas.Children.Clear();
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

        var selectedBorderBrush = (Brush)FindResource("EmeraldBrush");
        var normalBorderBrush = (Brush)FindResource("VioletBrush");
        var cardBg = (Brush)FindResource("BgCardBrush");
        var badgeViolet = (Brush)FindResource("VioletDarkBrush");
        var badgeEmerald = (Brush)FindResource("EmeraldDarkBrush");

        foreach (var mon in _monitors)
        {
            double x = offsetX + (mon.X - minX) * scale;
            double y = offsetY + (mon.Y - minY) * scale;
            double w = Math.Max(42, mon.Width * scale - 4);
            double h = Math.Max(34, mon.Height * scale - 4);
            bool isSelected = mon.Index == _selectedIndex;

            var grid = new Grid();

            var previewImg = new Image
            {
                Stretch = Stretch.UniformToFill,
                Opacity = 0.85
            };
            grid.Children.Add(previewImg);

            var overlay = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(130, 17, 14, 26))
            };
            grid.Children.Add(overlay);

            var infoStack = new StackPanel
            {
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(4)
            };

            var badge = new Border
            {
                Background = isSelected ? badgeEmerald : badgeViolet,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = mon.IsPrimary
                        ? Loc.T($"Screen {mon.Index} ★", $"Écran {mon.Index} ★")
                        : Loc.T($"Screen {mon.Index}", $"Écran {mon.Index}"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White
                }
            };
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

            string? previewSource = mon.CurrentWallpaperPath ?? mon.WindowsWallpaperPath;
            if (!string.IsNullOrWhiteSpace(previewSource) && File.Exists(previewSource))
            {
                string zoomTarget = previewSource;
                var zoomBtn = new System.Windows.Controls.Button
                {
                    Content = "🔍",
                    Width = 24,
                    Height = 22,
                    Padding = new Thickness(0),
                    FontSize = 11,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    VerticalAlignment = System.Windows.VerticalAlignment.Top,
                    Margin = new Thickness(4),
                    Background = new SolidColorBrush(Color.FromArgb(200, 17, 14, 26)),
                    BorderBrush = normalBorderBrush,
                    ToolTip = Loc.T("Enlarge current wallpaper on this screen", "Agrandir le fond actuel de cet écran")
                };
                zoomBtn.Click += (_, ev) =>
                {
                    ev.Handled = true;
                    ImagePreviewWindow.ShowSingle(Window.GetWindow(this), zoomTarget);
                };
                grid.Children.Add(zoomBtn);
            }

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
                ToolTip = $"{mon.DisplayName} ({mon.GdiName}) — {mon.Width}×{mon.Height}\n{mon.CurrentWallpaperPath ?? Loc.T("No wallpaper detected", "Aucun fond détecté")}",
                Child = grid
            };

            card.MouseLeftButtonUp += (_, _) =>
            {
                _selectedIndex = monIdx;
                MonitorSelected?.Invoke(monIdx);
                RenderMap();
            };

            Canvas.SetLeft(card, x);
            Canvas.SetTop(card, y);
            MapCanvas.Children.Add(card);

            if (!string.IsNullOrWhiteSpace(previewSource) && File.Exists(previewSource))
            {
                _ = LoadMonitorThumbnailAsync(previewSource, previewImg, ct);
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
