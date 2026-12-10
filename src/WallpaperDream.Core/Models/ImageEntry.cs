namespace WallpaperDream.Core.Models;

public sealed class ImageEntry
{
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FolderId { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public DateTime LastWriteTimeUtc { get; set; }
    public long FileSize { get; set; }
    public string? ThumbnailPath { get; set; }
}
