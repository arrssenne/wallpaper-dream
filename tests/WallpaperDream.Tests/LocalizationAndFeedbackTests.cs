using WallpaperDream.Core.Models;
using WallpaperDream.Core.Services;
using Xunit;

namespace WallpaperDream.Tests;

public sealed class LocalizationAndFeedbackTests
{
    [Fact]
    public void AppConfig_DefaultsToEnglish_AndLocSwitchesHotkeyLabels()
    {
        var cfg = new AppConfig();
        Assert.Equal("en", cfg.Language);

        string prevLang = Loc.CurrentLanguage;
        try
        {
            Loc.SetLanguage("en");
            Assert.False(Loc.IsFrench);
            ConfigService.EnsureDefaultHotkeys(cfg, 2);
            var enOpen = cfg.Hotkeys.First(h => h.ActionId == "picker.open");
            Assert.Equal("Open Quick Picker", enOpen.Label);

            Loc.SetLanguage("fr");
            Assert.True(Loc.IsFrench);
            ConfigService.EnsureDefaultHotkeys(cfg, 2);
            var frOpen = cfg.Hotkeys.First(h => h.ActionId == "picker.open");
            Assert.Equal("Ouvrir le Sélecteur Visuel", frOpen.Label);
        }
        finally
        {
            Loc.SetLanguage(prevLang);
        }
    }

    [Fact]
    public void FeedbackFormatter_BuildsCleanMarkdownAndGitHubUrl()
    {
        string title = FeedbackFormatter.BuildTitle("feature", "en");
        Assert.Equal("[Feature Idea] Wallpaper Dream", title);

        string md = FeedbackFormatter.BuildMarkdown(
            "feature",
            "Fast cursor warp and ambient blur",
            "Nothing annoying",
            "Per-monitor schedule presets",
            includeSystemInfo: true,
            appVersion: "1.1.0",
            runtimeDescription: ".NET 9.0",
            osDescription: "Microsoft Windows 11");

        Assert.Contains("## What I like", md);
        Assert.Contains("Fast cursor warp and ambient blur", md);
        Assert.Contains("## Feature ideas / Improvements", md);
        Assert.Contains("Per-monitor schedule presets", md);
        Assert.Contains("Wallpaper Dream v1.1.0", md);
        Assert.DoesNotContain("D:\\Documents", md, StringComparison.OrdinalIgnoreCase);

        string url = FeedbackFormatter.BuildGitHubIssueUrl(title, md);
        Assert.StartsWith("https://github.com/arrssenne/wallpaper-dream/issues/new?title=", url);
        Assert.Contains("&body=", url);

        string hugeBody = new string('x', 6000);
        string truncatedUrl = FeedbackFormatter.BuildGitHubIssueUrl(title, hugeBody);
        Assert.True(truncatedUrl.Length < 14000);
        Assert.Contains("Truncated", Uri.UnescapeDataString(truncatedUrl));
    }
}
