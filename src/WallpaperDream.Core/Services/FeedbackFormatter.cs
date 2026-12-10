using System.Runtime.InteropServices;
using System.Text;

namespace WallpaperDream.Core.Services;

public static class FeedbackFormatter
{
    public const string IssuesNewBaseUrl = "https://github.com/arrssenne/wallpaper-dream/issues/new";

    public static string BuildTitle(string? category, string? lang = null)
    {
        bool fr = string.Equals(Loc.NormalizeLanguage(lang), "fr", StringComparison.OrdinalIgnoreCase);
        return (category ?? "general").Trim().ToLowerInvariant() switch
        {
            "feature" => fr ? "[Idée] Wallpaper Dream" : "[Feature Idea] Wallpaper Dream",
            "bug" => fr ? "[Bug] Wallpaper Dream" : "[Bug Report] Wallpaper Dream",
            _ => fr ? "[Avis] Wallpaper Dream" : "[Feedback] Wallpaper Dream"
        };
    }

    public static string BuildMarkdown(
        string? category,
        string? liked,
        string? disliked,
        string? ideas,
        bool includeSystemInfo,
        string appVersion,
        string? runtimeDescription = null,
        string? osDescription = null)
    {
        string catLabel = (category ?? "general").Trim().ToLowerInvariant() switch
        {
            "feature" => "Feature Idea",
            "bug" => "Bug Report",
            _ => "General Feedback"
        };

        static string OrDash(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s.Trim();

        var sb = new StringBuilder();
        sb.AppendLine($"**Category:** {catLabel}");
        sb.AppendLine();
        sb.AppendLine("## What I like");
        sb.AppendLine(OrDash(liked));
        sb.AppendLine();
        sb.AppendLine("## What I dislike / Bugs");
        sb.AppendLine(OrDash(disliked));
        sb.AppendLine();
        sb.AppendLine("## Feature ideas / Improvements");
        sb.AppendLine(OrDash(ideas));

        if (includeSystemInfo)
        {
            string rt = string.IsNullOrWhiteSpace(runtimeDescription)
                ? RuntimeInformation.FrameworkDescription
                : runtimeDescription.Trim();
            string os = string.IsNullOrWhiteSpace(osDescription)
                ? RuntimeInformation.OSDescription
                : osDescription.Trim();

            sb.AppendLine();
            sb.AppendLine("## Environment");
            sb.AppendLine($"- App: Wallpaper Dream v{(string.IsNullOrWhiteSpace(appVersion) ? "1.1.0" : appVersion.Trim())}");
            sb.AppendLine($"- Runtime: {rt}");
            sb.AppendLine($"- OS: {os}");
        }

        return sb.ToString().TrimEnd();
    }

    public static string BuildGitHubIssueUrl(string title, string markdownBody)
    {
        string body = markdownBody ?? string.Empty;
        const int maxBodyChars = 4500;
        if (body.Length > maxBodyChars)
        {
            body = body[..maxBodyChars].TrimEnd() + "\n\n_(Truncated due to URL length limit)_";
        }

        return $"{IssuesNewBaseUrl}?title={Uri.EscapeDataString(title ?? string.Empty)}&body={Uri.EscapeDataString(body)}";
    }
}
