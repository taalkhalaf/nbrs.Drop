using nbrs.Drop.Engines.FileSystem;
using QPdfNet;
using QPdfNet.Enums;
using SkiaSharp;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Handles Flatten, Grayscale conversion, and Password Protect/Unlock operations.
/// </summary>
public static class PdfTransformEngine
{
    public static string Flatten(string inputPdfPath, string? outputFilePath = null, string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_مسطح", ".pdf")
            : outputFilePath;

        var exitCode = new Job()
            .InputFile(inputPdfPath)
            .FlattenAnnotations(FlattenAnnotations.All)
            .FlattenRotation()
            .RemoveAcroform()
            .OutputFile(targetPath)
            .Run(out var err);

        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"فشل تسطيح الملف: {err}");
        }

        return targetPath;
    }

    public static string ConvertToGrayscale(string inputPdfPath, string? outputFilePath = null, string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_رمادي", ".pdf")
            : outputFilePath;

        // Standard luminance matrix for crisp grayscale printing
        var grayMatrix = new float[]
        {
            0.299f, 0.587f, 0.114f, 0, 0,
            0.299f, 0.587f, 0.114f, 0, 0,
            0.299f, 0.587f, 0.114f, 0, 0,
            0,      0,      0,      1, 0
        };

        using var colorFilter = SKColorFilter.CreateColorMatrix(grayMatrix);
        using var paint = new SKPaint { ColorFilter = colorFilter, IsAntialias = true };

        using var renderer = new PdfThumbnailEngine();
        var pageCount = renderer.OpenDocument(inputPdfPath);

        using var doc = SKDocument.CreatePdf(targetPath);
        for (var i = 0; i < pageCount; i++)
        {
            var bmpBytes = renderer.RenderPageThumbnailBmp(i, maxWidth: 1500);
            using var bitmap = SKBitmap.Decode(bmpBytes)
                ?? throw new InvalidOperationException($"تعذر قراءة الصفحة {i + 1}.");

            // Convert pixel dimensions to ~72 DPI points while keeping aspect ratio (A4-friendly)
            const float pageWidthPt = 595f;
            var pageHeightPt = pageWidthPt * ((float)bitmap.Height / bitmap.Width);

            using var canvas = doc.BeginPage(pageWidthPt, pageHeightPt);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(
                image,
                new SKRect(0, 0, pageWidthPt, pageHeightPt),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
                paint);
            doc.EndPage();
        }

        doc.Close();
        return targetPath;
    }

    public static string Protect(
        string inputPdfPath,
        string userPassword,
        string? ownerPassword = null,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        if (string.IsNullOrEmpty(userPassword))
        {
            throw new InvalidOperationException("يرجى إدخال كلمة مرور صالحة.");
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_محمي", ".pdf")
            : outputFilePath;

        var effectiveOwner = string.IsNullOrEmpty(ownerPassword) ? userPassword : ownerPassword;
        var encryption = new Encryption256Bit(true, true, true, true, true, true, Modify.All, Print.Full);

        var exitCode = new Job()
            .InputFile(inputPdfPath)
            .Encrypt(userPassword, effectiveOwner, encryption)
            .OutputFile(targetPath)
            .Run(out var err);

        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"فشل حماية الملف: {err}");
        }

        return targetPath;
    }

    public static string Unlock(string inputPdfPath, string password, string? outputFilePath = null, string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_مفتوح", ".pdf")
            : outputFilePath;

        var job = new Job().InputFile(inputPdfPath);
        if (!string.IsNullOrEmpty(password))
        {
            job.Password(password);
        }

        var exitCode = job
            .Decrypt()
            .OutputFile(targetPath)
            .Run(out var err);

        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"فشل إزالة الحماية (تأكد من كلمة المرور): {err}");
        }

        return targetPath;
    }
}
