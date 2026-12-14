using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace nbrs.Drop.App.Services;

/// <summary>
/// Saves clipboard bitmap images to a temporary PNG file for immediate processing or Hold Shelf staging.
/// </summary>
public static class ClipboardHelper
{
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

        var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
        Directory.CreateDirectory(tempDir);

        var filePath = Path.Combine(tempDir, $"clipboard_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));

        using var fs = File.Create(filePath);
        encoder.Save(fs);
        return filePath;
    }
}
