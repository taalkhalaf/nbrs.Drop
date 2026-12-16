using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace nbrs.Drop.App.Services;

public sealed record OcrLanguageOption(string LanguageTag, string DisplayName);

/// <summary>
/// Extracts Arabic and English text from images and scanned PDFs locally using the built-in Windows 10/11 OCR engine.
/// </summary>
public static class OcrService
{
    public static IReadOnlyList<OcrLanguageOption> GetAvailableLanguages()
    {
        return OcrEngine.AvailableRecognizerLanguages
            .Select(l => new OcrLanguageOption(l.LanguageTag, l.DisplayName))
            .OrderByDescending(l => l.LanguageTag.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            .ThenBy(l => l.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static async Task<string> RecognizeImageFileAsync(string imagePath, string? preferredLanguageTag = null)
    {
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("الصورة غير موجودة.", imagePath);
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(imagePath);
            return await RecognizeImageBytesAsync(bytes, preferredLanguageTag);
        }
        catch
        {
            // Fallback through Worker (SkiaSharp/OpenCV) for formats WIC doesn't decode natively (e.g. WebP/ICO)
            var jpgBytes = await WorkerHostService.ExecuteAsync(w => w.PreviewScanAsync(
                new Core.Ipc.ScanPageSpec(imagePath, new List<Core.Ipc.ScanPoint>(), "Original", 0),
                maxWidth: 1800));
            return await RecognizeImageBytesAsync(jpgBytes, preferredLanguageTag);
        }
    }

    public static async Task<string> RecognizePdfAsync(
        string pdfPath,
        string? preferredLanguageTag = null,
        IProgress<(int Current, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(pdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", pdfPath);
        }

        await using var worker = new PdfWorkerClient();
        worker.Start();
        var pageCount = await worker.OpenPdfAsync(pdfPath, cancellationToken);
        var sb = new StringBuilder();

        for (var i = 0; i < pageCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report((i + 1, pageCount));

            var pageBytes = await worker.RenderThumbnailAsync(i, maxWidth: 1650, cancellationToken);
            var pageText = await RecognizeImageBytesAsync(pageBytes, preferredLanguageTag);

            if (pageCount > 1)
            {
                sb.AppendLine($"--- صفحة {i + 1} ---");
            }
            sb.AppendLine(string.IsNullOrWhiteSpace(pageText) ? "(لم يتم العثور على نص في هذه الصفحة)" : pageText);
            if (pageCount > 1)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().Trim();
    }

    public static async Task<string> RecognizeImageBytesAsync(byte[] imageBytes, string? preferredLanguageTag = null)
    {
        var engine = ResolveEngine(preferredLanguageTag);

        using var ras = new InMemoryRandomAccessStream();
        await ras.WriteAsync(imageBytes.AsBuffer());
        ras.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(ras);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(softwareBitmap);

        if (result.Lines is null || result.Lines.Count == 0)
        {
            return result.Text ?? string.Empty;
        }

        var sb = new StringBuilder();
        foreach (var line in result.Lines)
        {
            sb.AppendLine(line.Text);
        }
        return sb.ToString().Trim();
    }

    private static OcrEngine ResolveEngine(string? preferredLanguageTag)
    {
        if (!string.IsNullOrWhiteSpace(preferredLanguageTag))
        {
            var lang = new Language(preferredLanguageTag);
            if (OcrEngine.IsLanguageSupported(lang))
            {
                return OcrEngine.TryCreateFromLanguage(lang)
                    ?? throw new InvalidOperationException($"تعذر تهيئة محرك التعرف الضوئي للغة ({preferredLanguageTag}).");
            }
        }

        return OcrEngine.TryCreateFromUserProfileLanguages()
            ?? OcrEngine.AvailableRecognizerLanguages
                .Select(OcrEngine.TryCreateFromLanguage)
                .FirstOrDefault(e => e is not null)
            ?? throw new InvalidOperationException("لا توجد حزم لغة للتعرف الضوئي (OCR) مثبتة في ويندوز.");
    }
}
