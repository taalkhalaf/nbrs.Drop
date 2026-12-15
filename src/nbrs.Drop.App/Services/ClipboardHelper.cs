using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace nbrs.Drop.App.Services;

/// <summary>
/// Saves clipboard bitmap images to a temporary PNG file and manages automatic cleanup.
/// </summary>
public static class ClipboardHelper
{
    public static string TempFolder { get; } = Path.Combine(Path.GetTempPath(), "nbrs.Drop");

    public static string? TrySaveClipboardImage()
    {
        if (!Clipboard.ContainsImage())
        {
            return null;
        }

        var image = Clipboard.GetImage();
        if (image is null)
        {
            return null;
        }

        Directory.CreateDirectory(TempFolder);
        var filePath = Path.Combine(TempFolder, $"clipboard_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));

        using var fs = File.Create(filePath);
        encoder.Save(fs);
        return filePath;
    }

    public static bool IsTempClipboardFile(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path.StartsWith(TempFolder, StringComparison.OrdinalIgnoreCase) &&
        Path.GetFileName(path).StartsWith("clipboard_", StringComparison.OrdinalIgnoreCase);

    public static void TryDeleteTempFile(string path)
    {
        if (!IsTempClipboardFile(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore locked temp file cleanup errors
        }
    }

    public static void CleanupAllTempClipboardFiles()
    {
        try
        {
            if (!Directory.Exists(TempFolder))
            {
                return;
            }

            var patterns = new[] { "clipboard_*.png", "share_*.zip", "nbrs_fimg_*.pdf", "nbrs_overlay_*.pdf" };
            foreach (var pattern in patterns)
            {
                foreach (var file in Directory.EnumerateFiles(TempFolder, pattern))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch
                    {
                        // Ignore individual file lock
                    }
                }
            }
        }
        catch
        {
            // Ignore cleanup errors on exit
        }
    }
}
