using nbrs.Drop.Engines.FileSystem;
using SkiaSharp;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Exports all pages of a PDF document to JPG or PNG images using PDFium and SkiaSharp.
/// </summary>
public static class PdfToImagesEngine
{
    public static (string OutputDirectory, List<string> OutputFiles) Export(
        string inputPdfPath,
        string format = "jpg",
        int maxWidth = 1650,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var isPng = string.Equals(format, "png", StringComparison.OrdinalIgnoreCase);
        var ext = isPng ? ".png" : ".jpg";
        var encodedFormat = isPng ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
        var quality = isPng ? 100 : 90;

        var parentDir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var folderName = $"{baseName}_{(isPng ? "PNG" : "JPG")}";
        var outputDir = ResolveUniqueDirectory(parentDir, folderName);
        Directory.CreateDirectory(outputDir);

        using var renderer = new PdfThumbnailEngine();
        var pageCount = renderer.OpenDocument(inputPdfPath);
        var files = new List<string>(pageCount);

        for (var i = 0; i < pageCount; i++)
        {
            var bmpBytes = renderer.RenderPageThumbnailBmp(i, maxWidth);
            using var bitmap = SKBitmap.Decode(bmpBytes)
                ?? throw new InvalidOperationException($"تعذر ترميز الصفحة {i + 1}.");
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(encodedFormat, quality);

            var outPath = Path.Combine(outputDir, $"صفحة_{(i + 1):D2}{ext}");
            using var fs = File.Create(outPath);
            data.SaveTo(fs);
            files.Add(outPath);
        }

        return (outputDir, files);
    }

    private static string ResolveUniqueDirectory(string parentDir, string baseFolderName)
    {
        var candidate = Path.Combine(parentDir, baseFolderName);
        var counter = 2;
        while (Directory.Exists(candidate))
        {
            candidate = Path.Combine(parentDir, $"{baseFolderName} ({counter})");
            counter++;
        }

        return candidate;
    }
}
