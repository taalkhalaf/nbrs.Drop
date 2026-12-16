namespace nbrs.Drop.Core.FileSystem;

/// <summary>
/// Shared helpers for unique path resolution, file size formatting, and media extension classification.
/// </summary>
public static class FileHelper
{
    public static readonly string[] ImageExtensions =
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".ico", ".tif", ".tiff", ".gif"
    };

    public static bool IsImageExtension(string? ext) =>
        !string.IsNullOrEmpty(ext) &&
        ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);

    public static bool IsPdfExtension(string? ext) =>
        string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase);

    public static string ResolveUniquePath(string directory, string baseName, string extension)
    {
        var candidate = Path.Combine(directory, $"{baseName}{extension}");
        var counter = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{baseName} ({counter}){extension}");
            counter++;
        }

        return candidate;
    }

    public static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / (1024.0 * 1024.0):F1} MB"
            : $"{Math.Max(1, bytes / 1024.0):F0} KB";
}
