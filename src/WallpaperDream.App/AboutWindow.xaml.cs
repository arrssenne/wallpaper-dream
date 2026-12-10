using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Navigation;
using WallpaperDream.Core.Native;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace WallpaperDream.App;

public partial class AboutWindow : Window
{
    public const string KofiUrl = "https://ko-fi.com/aobasuzukaze635628471";

    public AboutWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
        };

        string version = ReadAppVersion();
        VersionBadgeText.Text = $"v{version}";
        VersionDetailText.Text = $"{version} (Windows x64)";
        RuntimeDetailText.Text = $"{RuntimeInformation.FrameworkDescription} • {RuntimeInformation.OSDescription}";
    }

    private static string ReadAppVersion()
    {
        var asm = Assembly.GetExecutingAssembly();
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            return plusIdx >= 0 ? infoVer[..plusIdx] : infoVer;
        }

        Version? ver = asm.GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.0";
    }

    private void OpenKofi_Click(object sender, RoutedEventArgs e) => OpenKofiUrl();

    private void KofiHyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        OpenKofiUrl();
        e.Handled = true;
    }

    private void OpenKofiUrl()
    {
        try
        {
            Process.Start(new ProcessStartInfo(KofiUrl) { UseShellExecute = true });
            StatusText.Text = "Page Ko-fi ouverte dans ton navigateur.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Impossible d'ouvrir le lien ({ex.Message}). Copie : {KofiUrl}";
        }
    }

    private void CopyKofi_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(KofiUrl);
            StatusText.Text = "Lien Ko-fi copié dans le presse-papiers !";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Erreur lors de la copie : {ex.Message}";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
