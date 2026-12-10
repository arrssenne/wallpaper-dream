namespace WallpaperDream.Core.Services;

public sealed class AppPaths
{
    public string DataDirectory { get; }
    public bool IsPortableMode { get; }
    public string ConfigPath => Path.Combine(DataDirectory, "config.json");
    public string RuntimePath => Path.Combine(DataDirectory, "runtime.json");
    public string CacheDirectory => Path.Combine(DataDirectory, "cache");
    public string ThumbnailsDirectory => Path.Combine(CacheDirectory, "thumbs");
    public string RenderedDirectory => Path.Combine(CacheDirectory, "rendered");
    public string LogPath => Path.Combine(DataDirectory, "wallpaper_dream.log");

    public AppPaths(string? explicitDataDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDataDirectory))
        {
            DataDirectory = explicitDataDirectory;
            IsPortableMode = true;
        }
        else
        {
            string baseDir = AppContext.BaseDirectory;
            if (IsDirectoryWritable(baseDir))
            {
                DataDirectory = baseDir;
                IsPortableMode = true;
            }
            else
            {
                DataDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WallpaperDream");
                IsPortableMode = false;
            }
        }

        EnsureDirectories();
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(ThumbnailsDirectory);
        Directory.CreateDirectory(RenderedDirectory);
    }

    public static bool IsDirectoryWritable(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string probe = Path.Combine(directory, $".wd_write_probe_{Environment.ProcessId}.tmp");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
