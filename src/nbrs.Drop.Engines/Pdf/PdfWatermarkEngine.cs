using System.Text;
using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.FileSystem;
using PDFiumCore;
using QPdfNet;
using QPdfNet.Enums;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Generates vector Arabic watermarks and page numbers using SkiaSharp + HarfBuzzSharp,
/// then overlays them onto the source PDF via QPDF.
/// </summary>
public static class PdfWatermarkEngine
{
    public static string Apply(
        string inputPdfPath,
        WatermarkOptions options,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        if (string.IsNullOrWhiteSpace(options.WatermarkText) && !options.AddPageNumbers)
        {
            throw new InvalidOperationException("يرجى إدخال نص علامة مائية أو تفعيل ترقيم الصفحات.");
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_موسوم", ".pdf")
            : outputFilePath;

        var pageSizes = ReadPageSizesInPoints(inputPdfPath);
        var tempOverlayPdf = Path.Combine(Path.GetTempPath(), $"nbrs_overlay_{Guid.NewGuid():N}.pdf");

        try
        {
            BuildOverlayPdf(tempOverlayPdf, pageSizes, options);

            var exitCode = new Job()
                .InputFile(inputPdfPath)
                .Overlay(tempOverlayPdf, "1-z", "1-z", null)
                .OutputFile(targetPath)
                .Run(out var err);

            if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
            {
                throw new InvalidOperationException($"فشل تطبيق العلامة المائية: {err}");
            }

            return targetPath;
        }
        finally
        {
            try
            {
                if (File.Exists(tempOverlayPdf))
                {
                    File.Delete(tempOverlayPdf);
                }
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }
    }

    private static List<(float Width, float Height)> ReadPageSizesInPoints(string pdfPath)
    {
        fpdfview.FPDF_InitLibrary();
        try
        {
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
        finally
        {
            fpdfview.FPDF_DestroyLibrary();
        }
    }

    private static void BuildOverlayPdf(
        string overlayPath,
        IReadOnlyList<(float Width, float Height)> pageSizes,
        WatermarkOptions options)
    {
        using var typeface = SKFontManager.Default.MatchCharacter('أ')
            ?? SKTypeface.Default;
        using var shaper = new SKShaper(typeface);

        var alpha = (byte)Math.Clamp((int)Math.Round(options.Opacity * 255f), 15, 230);
        using var watermarkFont = new SKFont(typeface, 42f);
        using var watermarkPaint = new SKPaint
        {
            Color = new SKColor(100, 116, 139, alpha),
            IsAntialias = true
        };

        using var numberFont = new SKFont(typeface, 12f);
        using var numberPaint = new SKPaint
        {
            Color = new SKColor(51, 65, 85, 220),
            IsAntialias = true
        };

        using var doc = SKDocument.CreatePdf(overlayPath);
        for (var i = 0; i < pageSizes.Count; i++)
        {
            var (w, h) = pageSizes[i];
            using var canvas = doc.BeginPage(w, h);

            if (!string.IsNullOrWhiteSpace(options.WatermarkText))
            {
                var wmText = options.WatermarkText.Trim();
                var shaped = shaper.Shape(wmText, watermarkFont);
                var textWidth = shaped.Width;

                canvas.Save();
                canvas.Translate(w / 2f, h / 2f);
                canvas.RotateDegrees(options.AngleDegrees);
                canvas.DrawShapedText(shaper, wmText, -textWidth / 2f, watermarkFont.Size / 3f, SKTextAlign.Left, watermarkFont, watermarkPaint);
                canvas.Restore();
            }

            if (options.AddPageNumbers)
            {
                var numStr = FormatPageNumber(i + 1, pageSizes.Count, options.UseArabicIndicDigits);
                var shapedNum = shaper.Shape(numStr, numberFont);
                var x = options.PageNumberPosition switch
                {
                    "BottomLeft" => 32f,
                    "BottomRight" => Math.Max(32f, w - shapedNum.Width - 32f),
                    _ => (w - shapedNum.Width) / 2f
                };
                var y = h - 24f;
                canvas.DrawShapedText(shaper, numStr, x, y, SKTextAlign.Left, numberFont, numberPaint);
            }

            doc.EndPage();
        }

        doc.Close();
    }

    private static string FormatPageNumber(int page, int total, bool arabicIndic)
    {
        var raw = arabicIndic ? $"{ToArabicIndic(page)} / {ToArabicIndic(total)}" : $"{page} / {total}";
        return raw;
    }

    private static string ToArabicIndic(int number)
    {
        var s = number.ToString();
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            sb.Append(ch is >= '0' and <= '9' ? (char)('\u0660' + (ch - '0')) : ch);
        }
        return sb.ToString();
    }
}
