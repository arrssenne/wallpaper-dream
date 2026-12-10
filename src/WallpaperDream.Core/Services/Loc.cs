namespace WallpaperDream.Core.Services;

public static class Loc
{
    public static string CurrentLanguage { get; private set; } = "en";

    public static bool IsFrench => string.Equals(CurrentLanguage, "fr", StringComparison.OrdinalIgnoreCase);

    public static event Action? LanguageChanged;

    public static string NormalizeLanguage(string? lang)
        => !string.IsNullOrWhiteSpace(lang) && lang.Trim().StartsWith("fr", StringComparison.OrdinalIgnoreCase)
            ? "fr"
            : "en";

    public static void SetLanguage(string? lang)
    {
        string normalized = NormalizeLanguage(lang);
        if (string.Equals(CurrentLanguage, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        CurrentLanguage = normalized;
        LanguageChanged?.Invoke();
    }

    public static string T(string en, string fr) => IsFrench ? fr : en;
}
