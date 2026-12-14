using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;
using Cursors = System.Windows.Input.Cursors;
using Image = SixLabors.ImageSharp.Image;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace WallpaperDream.App;

public partial class ImagePreviewWindow : Window
{
    private readonly IReadOnlyList<string> _paths;
    private readonly Func<string, Task>? _onPrimaryAction;

    private int _currentIndex;
    private bool _fitMode = true;
    private double _zoomFactor = 1.0;
    private int _naturalWidth;
    private int _naturalHeight;
    private CancellationTokenSource? _loadCts;
    private bool _isPanning;
    private Point _panStartPoint;
    private double _panStartH;
    private double _panStartV;

    public ImagePreviewWindow(
        IReadOnlyList<string> paths,
        int initialIndex,
        string? primaryActionLabel = null,
        Func<string, Task>? onPrimaryAction = null)
    {
        InitializeComponent();
        _paths = paths;
        _currentIndex = Math.Clamp(initialIndex, 0, Math.Max(0, paths.Count - 1));
        _onPrimaryAction = onPrimaryAction;

        Icon = BitmapFrame.Create(
            new Uri("pack://application:,,,/Assets/app_icon.ico", UriKind.Absolute));

        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
        };

        if (!string.IsNullOrWhiteSpace(primaryActionLabel) && onPrimaryAction is not null)
        {
            PrimaryActionBtn.Content = primaryActionLabel;
            PrimaryActionBtn.Visibility = Visibility.Visible;
        }

        bool hasMultiple = _paths.Count > 1;
        PrevNavBtn.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        NextNavBtn.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;

        _ = LoadCurrentImageAsync();
    }

    public static void ShowSingle(
        Window? owner,
        string filePath,
        string? primaryActionLabel = null,
        Func<string, Task>? onPrimaryAction = null)
    {
        ShowGallery(owner, [filePath], 0, primaryActionLabel, onPrimaryAction);
    }

    public static void ShowGallery(
        Window? owner,
        IReadOnlyList<string> paths,
        int initialIndex,
        string? primaryActionLabel = null,
        Func<string, Task>? onPrimaryAction = null)
    {
        if (paths.Count == 0) return;

        var win = new ImagePreviewWindow(paths, initialIndex, primaryActionLabel, onPrimaryAction);
        if (owner is not null && owner.IsVisible)
        {
            win.Owner = owner;
        }
        win.Show();
        win.Activate();
    }

    private async Task LoadCurrentImageAsync()
    {
        if (_currentIndex < 0 || _currentIndex >= _paths.Count) return;

        string path = _paths[_currentIndex];
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        PrevNavBtn.IsEnabled = _paths.Count > 1 && _currentIndex > 0;
        NextNavBtn.IsEnabled = _paths.Count > 1 && _currentIndex < _paths.Count - 1;

        FileNameText.Text = Path.GetFileName(path);
        Title = $"Wallpaper Dream — {Path.GetFileName(path)}";
        FileInfoText.Text = path;
        LoadingText.Visibility = Visibility.Visible;
        PreviewImage.Source = null;

        if (!File.Exists(path))
        {
            LoadingText.Text = Loc.T("File not found.", "Fichier introuvable.");
            return;
        }

        try
        {
            var fi = new FileInfo(path);
            double sizeMb = fi.Length / (1024.0 * 1024.0);

            var bmp = await Task.Run(async () =>
            {
                using var img = await Image.LoadAsync<Bgra32>(path, ct);
                img.Mutate(ctx => ctx.AutoOrient());
                byte[] pixels = new byte[img.Width * img.Height * 4];
                img.CopyPixelDataTo(pixels);
                var source = BitmapSource.Create(
                    img.Width,
                    img.Height,
                    96,
                    96,
                    PixelFormats.Bgra32,
                    null,
                    pixels,
                    img.Width * 4);
                source.Freeze();
                return source;
            }, ct);

            if (ct.IsCancellationRequested) return;

            _naturalWidth = bmp.PixelWidth;
            _naturalHeight = bmp.PixelHeight;
            PreviewImage.Source = bmp;
            LoadingText.Visibility = Visibility.Collapsed;

            string counter = _paths.Count > 1 ? $" ({_currentIndex + 1}/{_paths.Count})" : string.Empty;
            string unit = Loc.T("MB", "Mo");
            FileInfoText.Text = $"{_naturalWidth}×{_naturalHeight} px • {sizeMb:F2} {unit}{counter} • {path}";

            _fitMode = true;
            ApplyZoomLayout();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                LoadingText.Text = Loc.T(
                    $"Unable to display image: {ex.Message}",
                    $"Impossible d'afficher l'image : {ex.Message}");
            }
        }
    }

    private void ApplyZoomLayout()
    {
        if (_naturalWidth <= 0 || _naturalHeight <= 0) return;

        double viewW = Math.Max(100, PreviewScroll.ViewportWidth - 12);
        double viewH = Math.Max(100, PreviewScroll.ViewportHeight - 12);

        if (_fitMode)
        {
            double fitScale = Math.Min(1.0, Math.Min(viewW / _naturalWidth, viewH / _naturalHeight));
            _zoomFactor = fitScale;
            PreviewImage.Width = _naturalWidth * fitScale;
            PreviewImage.Height = _naturalHeight * fitScale;
            ZoomPercentText.Text = Loc.T(
                $"Fit ({(int)Math.Round(fitScale * 100)}%)",
                $"Ajusté ({(int)Math.Round(fitScale * 100)}%)");
            PreviewScroll.Cursor = Cursors.Arrow;
        }
        else
        {
            PreviewImage.Width = _naturalWidth * _zoomFactor;
            PreviewImage.Height = _naturalHeight * _zoomFactor;
            ZoomPercentText.Text = $"{(int)Math.Round(_zoomFactor * 100)}%";
            PreviewScroll.Cursor = (_naturalWidth * _zoomFactor > viewW || _naturalHeight * _zoomFactor > viewH)
                ? Cursors.SizeAll
                : Cursors.Arrow;
        }
    }

    private void StepZoom(double multiplier)
    {
        _fitMode = false;
        _zoomFactor = Math.Clamp(_zoomFactor * multiplier, 0.10, 6.0);
        ApplyZoomLayout();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => StepZoom(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => StepZoom(0.80);

    private void ZoomFit_Click(object sender, RoutedEventArgs e)
    {
        _fitMode = true;
        ApplyZoomLayout();
    }

    private void Zoom100_Click(object sender, RoutedEventArgs e)
    {
        _fitMode = false;
        _zoomFactor = 1.0;
        ApplyZoomLayout();
    }

    private void PreviewScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_fitMode)
        {
            ApplyZoomLayout();
        }
    }

    private void PreviewScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        StepZoom(e.Delta > 0 ? 1.18 : 0.85);
        e.Handled = true;
    }

    private void PreviewScroll_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_fitMode) return;
        _isPanning = true;
        _panStartPoint = e.GetPosition(PreviewScroll);
        _panStartH = PreviewScroll.HorizontalOffset;
        _panStartV = PreviewScroll.VerticalOffset;
        PreviewScroll.CaptureMouse();
    }

    private void PreviewScroll_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning) return;
        Point current = e.GetPosition(PreviewScroll);
        PreviewScroll.ScrollToHorizontalOffset(_panStartH - (current.X - _panStartPoint.X));
        PreviewScroll.ScrollToVerticalOffset(_panStartV - (current.Y - _panStartPoint.Y));
    }

    private void PreviewScroll_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            PreviewScroll.ReleaseMouseCapture();
        }
    }

    private void PrevNav_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex > 0)
        {
            _currentIndex--;
            _ = LoadCurrentImageAsync();
        }
    }

    private void NextNav_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex < _paths.Count - 1)
        {
            _currentIndex++;
            _ = LoadCurrentImageAsync();
        }
    }

    private async void PrimaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (_onPrimaryAction is null || _currentIndex < 0 || _currentIndex >= _paths.Count) return;
        string path = _paths[_currentIndex];
        await _onPrimaryAction(path);
        Close();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Left && _currentIndex > 0)
        {
            _currentIndex--;
            _ = LoadCurrentImageAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Right && _currentIndex < _paths.Count - 1)
        {
            _currentIndex++;
            _ = LoadCurrentImageAsync();
            e.Handled = true;
        }
        else if (e.Key is Key.Add or Key.OemPlus)
        {
            StepZoom(1.25);
            e.Handled = true;
        }
        else if (e.Key is Key.Subtract or Key.OemMinus)
        {
            StepZoom(0.80);
            e.Handled = true;
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        PreviewImage.Source = null;
    }
}
