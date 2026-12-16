using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.FileSystem;
using OpenCvSharp;
using PDFiumCore;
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

    public static string RotateAll(
        string inputPdfPath,
        int degrees,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var normDeg = ((degrees % 360) + 360) % 360;
        var rotation = normDeg switch
        {
            90 => Rotation.Rotate90,
            180 => Rotation.Rotate180,
            270 => Rotation.Rotate270,
            _ => throw new InvalidOperationException("زاوية التدوير يجب أن تكون 90 أو 180 أو 270.")
        };

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_مدور", ".pdf")
            : outputFilePath;

        var exitCode = new Job()
            .InputFile(inputPdfPath)
            .Rotate(rotation, "1-z")
            .OutputFile(targetPath)
            .Run(out var err);

        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"فشل تدوير الملف: {err}");
        }

        return targetPath;
    }

    public static string Repair(
        string inputPdfPath,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_مصلح", ".pdf")
            : outputFilePath;

        var exitCode = new Job()
            .InputFile(inputPdfPath)
            .OutputFile(targetPath)
            .Run(out var err);

        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"تعذر إصلاح الملف: {err}");
        }

        return targetPath;
    }

    public static string SignPage(
        string inputPdfPath,
        PdfSignaturePlacement placement,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        if (string.IsNullOrWhiteSpace(placement.SignaturePngPath) || !File.Exists(placement.SignaturePngPath))
        {
            throw new FileNotFoundException("ملف صورة التوقيع غير موجود.", placement.SignaturePngPath);
        }

        var pageSizes = ReadPageSizesInPoints(inputPdfPath);
        if (placement.PageNumber < 1 || placement.PageNumber > pageSizes.Count)
        {
            throw new InvalidOperationException("رقم الصفحة المحدد للتوقيع غير صالح.");
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_موقع", ".pdf")
            : outputFilePath;

        var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
        Directory.CreateDirectory(tempDir);
        var tempOverlayPdf = Path.Combine(tempDir, $"nbrs_sign_{Guid.NewGuid():N}.pdf");

        try
        {
            using var sigBitmap = SKBitmap.Decode(placement.SignaturePngPath)
                ?? throw new InvalidOperationException("تعذر قراءة صورة التوقيع.");
            using var sigImage = SKImage.FromBitmap(sigBitmap);

            using (var doc = SKDocument.CreatePdf(tempOverlayPdf))
            {
                for (var i = 0; i < pageSizes.Count; i++)
                {
                    var (w, h) = pageSizes[i];
                    using var canvas = doc.BeginPage(w, h);
                    if (i + 1 == placement.PageNumber)
                    {
                        var rx = (float)Math.Clamp(placement.Rect.X, 0.0, 0.98) * w;
                        var ry = (float)Math.Clamp(placement.Rect.Y, 0.0, 0.98) * h;
                        var rw = Math.Max(12f, (float)Math.Clamp(placement.Rect.Width, 0.02, 1.0) * w);
                        var rh = Math.Max(8f, (float)Math.Clamp(placement.Rect.Height, 0.02, 1.0) * h);
                        canvas.DrawImage(
                            sigImage,
                            new SKRect(rx, ry, rx + rw, ry + rh),
                            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    }
                    doc.EndPage();
                }
                doc.Close();
            }

            var exitCode = new Job()
                .InputFile(inputPdfPath)
                .Overlay(tempOverlayPdf, "1-z", "1-z", null)
                .OutputFile(targetPath)
                .Run(out var err);

            if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
            {
                throw new InvalidOperationException($"فشل إضافة التوقيع: {err}");
            }

            return targetPath;
        }
        finally
        {
            try { if (File.Exists(tempOverlayPdf)) File.Delete(tempOverlayPdf); } catch { }
        }
    }

    public static string CropMargins(
        string inputPdfPath,
        NormalizedRect cropRect,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_مقصوص", ".pdf")
            : outputFilePath;

        using var renderer = new PdfThumbnailEngine();
        var pageCount = renderer.OpenDocument(inputPdfPath);

        using var doc = SKDocument.CreatePdf(targetPath);
        for (var i = 0; i < pageCount; i++)
        {
            var bmpBytes = renderer.RenderPageThumbnailBmp(i, maxWidth: 1500);
            using var bitmap = SKBitmap.Decode(bmpBytes)
                ?? throw new InvalidOperationException($"تعذر قراءة الصفحة {i + 1}.");

            var sx = Math.Clamp((float)cropRect.X * bitmap.Width, 0, bitmap.Width - 2);
            var sy = Math.Clamp((float)cropRect.Y * bitmap.Height, 0, bitmap.Height - 2);
            var sw = Math.Clamp((float)cropRect.Width * bitmap.Width, 2, bitmap.Width - sx);
            var sh = Math.Clamp((float)cropRect.Height * bitmap.Height, 2, bitmap.Height - sy);

            const float targetWidthPt = 595f;
            var targetHeightPt = targetWidthPt * (sh / sw);

            using var canvas = doc.BeginPage(targetWidthPt, targetHeightPt);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(
                image,
                new SKRect(sx, sy, sx + sw, sy + sh),
                new SKRect(0, 0, targetWidthPt, targetHeightPt),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            doc.EndPage();
        }

        doc.Close();
        return targetPath;
    }

    public static string RedactRegions(
        string inputPdfPath,
        IReadOnlyList<PdfPageRegion> regions,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        if (regions.Count == 0)
        {
            throw new InvalidOperationException("يرجى تحديد منطقة واحدة على الأقل للتنقيح.");
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_منقح", ".pdf")
            : outputFilePath;

        using var renderer = new PdfThumbnailEngine();
        var pageCount = renderer.OpenDocument(inputPdfPath);

        using var blackPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
        using var doc = SKDocument.CreatePdf(targetPath);

        for (var i = 0; i < pageCount; i++)
        {
            var bmpBytes = renderer.RenderPageThumbnailBmp(i, maxWidth: 1500);
            using var bitmap = SKBitmap.Decode(bmpBytes)
                ?? throw new InvalidOperationException($"تعذر قراءة الصفحة {i + 1}.");

            const float pageWidthPt = 595f;
            var pageHeightPt = pageWidthPt * ((float)bitmap.Height / bitmap.Width);

            using var canvas = doc.BeginPage(pageWidthPt, pageHeightPt);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(
                image,
                new SKRect(0, 0, pageWidthPt, pageHeightPt),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

            foreach (var reg in regions.Where(r => r.PageNumber == i + 1))
            {
                var rx = (float)Math.Clamp(reg.Rect.X, 0.0, 1.0) * pageWidthPt;
                var ry = (float)Math.Clamp(reg.Rect.Y, 0.0, 1.0) * pageHeightPt;
                var rw = (float)Math.Clamp(reg.Rect.Width, 0.005, 1.0) * pageWidthPt;
                var rh = (float)Math.Clamp(reg.Rect.Height, 0.005, 1.0) * pageHeightPt;
                canvas.DrawRect(new SKRect(rx, ry, rx + rw, ry + rh), blackPaint);
            }

            doc.EndPage();
        }

        doc.Close();
        return targetPath;
    }

    public static byte[] ComparePagesVisual(
        string pdfPathA,
        string pdfPathB,
        int pageIndex,
        int maxWidth = 800)
    {
        if (!File.Exists(pdfPathA) || !File.Exists(pdfPathB))
        {
            throw new FileNotFoundException("أحد ملفي الـ PDF غير موجود.");
        }

        using var engA = new PdfThumbnailEngine();
        using var engB = new PdfThumbnailEngine();
        var countA = engA.OpenDocument(pdfPathA);
        var countB = engB.OpenDocument(pdfPathB);

        if (pageIndex < 0 || (pageIndex >= countA && pageIndex >= countB))
        {
            throw new InvalidOperationException("رقم الصفحة خارج نطاق الملفين.");
        }

        byte[]? bytesA = pageIndex < countA ? engA.RenderPageThumbnailBmp(pageIndex, maxWidth) : null;
        byte[]? bytesB = pageIndex < countB ? engB.RenderPageThumbnailBmp(pageIndex, maxWidth) : null;

        using var matA = bytesA is not null
            ? Cv2.ImDecode(bytesA, ImreadModes.Color)
            : new Mat(600, maxWidth, MatType.CV_8UC3, Scalar.White);
        using var matB = bytesB is not null
            ? Cv2.ImDecode(bytesB, ImreadModes.Color)
            : new Mat(matA.Rows, matA.Cols, MatType.CV_8UC3, Scalar.White);

        if (matA.Size() != matB.Size())
        {
            Cv2.Resize(matB, matB, matA.Size(), 0, 0, InterpolationFlags.Area);
        }

        using var diff = new Mat();
        using var gray = new Mat();
        using var mask = new Mat();
        Cv2.Absdiff(matA, matB, diff);
        Cv2.CvtColor(diff, gray, ColorConversionCodes.BGR2GRAY);
        Cv2.Threshold(gray, mask, 22, 255, ThresholdTypes.Binary);

        // Blend original and highlight changed regions in vivid red
        using var output = new Mat();
        Cv2.AddWeighted(matA, 0.45, matB, 0.55, 0, output);
        output.SetTo(new Scalar(40, 40, 235), mask);

        Cv2.ImEncode(".jpg", output, out var jpgBytes, new ImageEncodingParam(ImwriteFlags.JpegQuality, 88));
        return jpgBytes;
    }

    private static List<(float Width, float Height)> ReadPageSizesInPoints(string pdfPath)
    {
        PdfThumbnailEngine.EnsureLibraryInitialized();
        var doc = fpdfview.FPDF_LoadDocument(pdfPath, null);
        if (doc is null || doc.__Instance == nint.Zero)
        {
            throw new InvalidOperationException("تعذر قراءة أبعاد صفحات الـ PDF.");
        }

        try
        {
            var count = fpdfview.FPDF_GetPageCount(doc);
            var sizes = new List<(float, float)>(count);
            for (var i = 0; i < count; i++)
            {
                var page = fpdfview.FPDF_LoadPage(doc, i);
                if (page is not null && page.__Instance != nint.Zero)
                {
                    var w = fpdfview.FPDF_GetPageWidthF(page);
                    var h = fpdfview.FPDF_GetPageHeightF(page);
                    fpdfview.FPDF_ClosePage(page);
                    sizes.Add((w > 0 ? w : 595f, h > 0 ? h : 842f));
                }
                else
                {
                    sizes.Add((595f, 842f));
                }
            }
            return sizes;
        }
        finally
        {
            fpdfview.FPDF_CloseDocument(doc);
        }
    }
}
