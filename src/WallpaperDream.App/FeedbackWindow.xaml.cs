using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace WallpaperDream.App;

public partial class FeedbackWindow : Window
{
    public FeedbackWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowInterop.EnableDarkTitleBar(hwnd);
        };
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
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.1.0";
    }

    private bool HasAnyContent()
        => !string.IsNullOrWhiteSpace(LikedBox.Text)
           || !string.IsNullOrWhiteSpace(DislikedBox.Text)
           || !string.IsNullOrWhiteSpace(IdeasBox.Text);

    private string SelectedCategoryTag()
        => (CategoryCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "general";

    private string BuildCurrentMarkdown()
        => FeedbackFormatter.BuildMarkdown(
            SelectedCategoryTag(),
            LikedBox.Text,
            DislikedBox.Text,
            IdeasBox.Text,
            IncludeSysInfoCheck.IsChecked == true,
            ReadAppVersion());

    private void SendGitHub_Click(object sender, RoutedEventArgs e)
    {
        if (!HasAnyContent())
        {
            StatusText.Text = Loc.T(
                "Please write at least one line in any field first.",
                "Merci d'écrire au moins une ligne dans l'un des champs.");
            return;
        }

        string title = FeedbackFormatter.BuildTitle(SelectedCategoryTag(), Loc.CurrentLanguage);
        string body = BuildCurrentMarkdown();
        string url = FeedbackFormatter.BuildGitHubIssueUrl(title, body);

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            StatusText.Text = Loc.T(
                "Pre-filled GitHub Issue opened in your browser!",
                "Issue GitHub pré-remplie ouverte dans ton navigateur !");
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.T(
                $"Unable to open browser ({ex.Message}). Use Copy Feedback instead.",
                $"Impossible d'ouvrir le navigateur ({ex.Message}). Utilise Copier l'avis.");
        }
    }

    private void CopyFeedback_Click(object sender, RoutedEventArgs e)
    {
        if (!HasAnyContent())
        {
            StatusText.Text = Loc.T(
                "Please write at least one line before copying.",
                "Merci d'écrire au moins une ligne avant de copier.");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(BuildCurrentMarkdown());
            StatusText.Text = Loc.T(
                "Formatted feedback copied to clipboard!",
                "Avis formaté copié dans le presse-papiers !");
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.T(
                $"Copy error: {ex.Message}",
                $"Erreur lors de la copie : {ex.Message}");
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
