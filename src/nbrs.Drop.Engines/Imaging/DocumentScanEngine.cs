using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.FileSystem;
using OpenCvSharp;
using SkiaSharp;

namespace nbrs.Drop.Engines.Imaging;

/// <summary>
/// Performs 4-point perspective correction and CamScanner-style document enhancement using OpenCvSharp,
/// and exports scanned pages as A4 PDFs via SkiaSharp.
/// </summary>
public static class DocumentScanEngine
{
    public static byte[] PreviewScanJpeg(ScanPageSpec spec, int maxPreviewWidth = 900, int quality = 85)
    {
        using var processed = ProcessPageMat(spec);
        if (processed.Width > maxPreviewWidth)
        {
            var scale = (double)maxPreviewWidth / processed.Width;
            var newH = Math.Max(1, (int)Math.Round(processed.Height * scale));
            Cv2.Resize(processed, processed, new Size(maxPreviewWidth, newH), 0, 0, InterpolationFlags.Area);
        }

        Cv2.ImEncode(".jpg", processed, out var jpgBytes, new ImageEncodingParam(ImwriteFlags.JpegQuality, quality));
        return jpgBytes;
    }

    public static string ExportToA4Pdf(IReadOnlyList<ScanPageSpec> pages, string? outputPdfPath = null, string? customOutputDirectory = null)
    {
        if (pages.Count == 0)
        {
            throw new InvalidOperationException("لا توجد صفحات للتصدير.");
        }

        var firstPath = pages[0].ImagePath;
        var dir = OutputDirectoryHelper.Resolve(firstPath, customOutputDirectory);
        var baseName = pages.Count == 1
            ? $"{Path.GetFileNameWithoutExtension(firstPath)}_ممسوح"
            : $"مستند_ممسوح_{DateTime.Now:yyyyMMdd}";

        var targetPath = string.IsNullOrWhiteSpace(outputPdfPath)
            ? ResolveUniquePdfPath(dir, baseName)
            : outputPdfPath;

        // Standard A4 at 72 DPI: 595 x 842 pt
        const float a4Width = 595f;
        const float a4Height = 842f;
        const float margin = 16f;

        try
        {
            using var doc = SKDocument.CreatePdf(targetPath);
            foreach (var spec in pages)
            {
                using var mat = ProcessPageMat(spec);
                Cv2.ImEncode(".png", mat, out var pngBytes);
                using var bitmap = SKBitmap.Decode(pngBytes)
                    ?? throw new InvalidOperationException("تعذر ترميز الصفحة الممسوحة.");

                var availW = a4Width - (margin * 2);
                var availH = a4Height - (margin * 2);
                var scale = Math.Min(availW / bitmap.Width, availH / bitmap.Height);
                var drawW = bitmap.Width * scale;
                var drawH = bitmap.Height * scale;
                var x = (a4Width - drawW) / 2f;
                var y = (a4Height - drawH) / 2f;

                using var canvas = doc.BeginPage(a4Width, a4Height);
                canvas.Clear(SKColors.White);
                using var skImage = SKImage.FromBitmap(bitmap);
                canvas.DrawImage(
                    skImage,
                    new SKRect(x, y, x + drawW, y + drawH),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                doc.EndPage();
            }

            doc.Close();
            return targetPath;
        }
        catch
        {
            try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
            throw;
        }
    }

    private static Mat ProcessPageMat(ScanPageSpec spec)
    {
        if (!File.Exists(spec.ImagePath))
        {
            throw new FileNotFoundException("الصورة غير موجودة.", spec.ImagePath);
        }

        using var raw = DecodeToBgrMat(spec.ImagePath);
        using var rotated = ApplyRotation(raw, spec.RotationDegrees);
        var warped = ApplyPerspectiveWarp(rotated, spec.Corners);

        try
        {
            return ApplyFilter(warped, spec.Filter);
        }
        finally
        {
            warped.Dispose();
        }
    }

    private static Mat DecodeToBgrMat(string imagePath)
    {
        var raw = Cv2.ImDecode(File.ReadAllBytes(imagePath), ImreadModes.Color);
        if (!raw.Empty())
        {
            return raw;
        }

        raw.Dispose();
        using var codec = SKCodec.Create(imagePath)
            ?? throw new InvalidOperationException("تعذر قراءة الصورة.");

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var skBmp = new SKBitmap(info);
        var result = codec.GetPixels(skBmp.Info, skBmp.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
        {
            throw new InvalidOperationException("تعذر فك ترميز الصورة.");
        }

        using var bgra = new Mat(skBmp.Height, skBmp.Width, MatType.CV_8UC4);
        var bytes = skBmp.GetPixelSpan().ToArray();
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bgra.Data, bytes.Length);

        var bgr = new Mat();
        Cv2.CvtColor(bgra, bgr, ColorConversionCodes.BGRA2BGR);
        return bgr;
    }

    private static Mat ApplyRotation(Mat src, int degrees)
    {
        var norm = ((degrees % 360) + 360) % 360;
        var dst = new Mat();
        switch (norm)
        {
            case 90:
                Cv2.Rotate(src, dst, RotateFlags.Rotate90Clockwise);
                break;
            case 180:
                Cv2.Rotate(src, dst, RotateFlags.Rotate180);
                break;
            case 270:
                Cv2.Rotate(src, dst, RotateFlags.Rotate90Counterclockwise);
                break;
            default:
                src.CopyTo(dst);
                break;
        }
        return dst;
    }

    private static Mat ApplyPerspectiveWarp(Mat src, IReadOnlyList<ScanPoint> corners)
    {
        if (corners.Count != 4)
        {
            var copy = new Mat();
            src.CopyTo(copy);
            return copy;
        }

        var w = src.Width;
        var h = src.Height;

        var srcPts = new[]
        {
            new Point2f((float)(corners[0].X * w), (float)(corners[0].Y * h)),
            new Point2f((float)(corners[1].X * w), (float)(corners[1].Y * h)),
            new Point2f((float)(corners[2].X * w), (float)(corners[2].Y * h)),
            new Point2f((float)(corners[3].X * w), (float)(corners[3].Y * h))
        };

        var widthTop = Distance(srcPts[0], srcPts[1]);
        var widthBottom = Distance(srcPts[3], srcPts[2]);
        var outWidth = Math.Max(64, (int)Math.Round(Math.Max(widthTop, widthBottom)));

        var heightLeft = Distance(srcPts[0], srcPts[3]);
        var heightRight = Distance(srcPts[1], srcPts[2]);
        var outHeight = Math.Max(64, (int)Math.Round(Math.Max(heightLeft, heightRight)));

        var dstPts = new[]
        {
            new Point2f(0, 0),
            new Point2f(outWidth - 1, 0),
            new Point2f(outWidth - 1, outHeight - 1),
            new Point2f(0, outHeight - 1)
        };

        using var matrix = Cv2.GetPerspectiveTransform(srcPts, dstPts);
        var warped = new Mat();
        Cv2.WarpPerspective(src, warped, matrix, new Size(outWidth, outHeight), InterpolationFlags.Linear);
        return warped;
    }

    private static Mat ApplyFilter(Mat src, string filter)
    {
        if (string.Equals(filter, "SharpBW", StringComparison.OrdinalIgnoreCase))
        {
            using var gray = new Mat();
            Cv2.CvtColor(src, gray, ColorConversionCodes.BGR2GRAY);
            using var bw = new Mat();
            Cv2.AdaptiveThreshold(gray, bw, 255, AdaptiveThresholdTypes.GaussianC, ThresholdTypes.Binary, 21, 10);
            var result = new Mat();
            Cv2.CvtColor(bw, result, ColorConversionCodes.GRAY2BGR);
            return result;
        }

        if (string.Equals(filter, "EnhancedColor", StringComparison.OrdinalIgnoreCase))
        {
            // Shadow removal & paper whitening per channel
            var channels = Cv2.Split(src);
            var normalizedChannels = new Mat?[channels.Length];
            try
            {
                using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(15, 15));

                for (var i = 0; i < channels.Length; i++)
                {
                    using var dilated = new Mat();
                    using var bg = new Mat();
                    using var diff = new Mat();
                    Cv2.Dilate(channels[i], dilated, kernel);
                    Cv2.MedianBlur(dilated, bg, 21);
                    Cv2.Absdiff(channels[i], bg, diff);
                    Cv2.BitwiseNot(diff, diff);

                    var norm = new Mat();
                    Cv2.Normalize(diff, norm, 0, 255, NormTypes.MinMax);
                    normalizedChannels[i] = norm;
                }

                var merged = new Mat();
                Cv2.Merge(normalizedChannels!, merged);

                // Slight contrast & brightness boost
                merged.ConvertTo(merged, -1, 1.15, -18);
                return merged;
            }
            finally
            {
                foreach (var ch in channels) ch?.Dispose();
                foreach (var nch in normalizedChannels) nch?.Dispose();
            }
        }

        var original = new Mat();
        src.CopyTo(original);
        return original;
    }

    private static float Distance(Point2f a, Point2f b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return MathF.Sqrt((dx * dx) + (dy * dy));
    }

    private static string ResolveUniquePdfPath(string directory, string baseName)
    {
        var candidate = Path.Combine(directory, $"{baseName}.pdf");
        var counter = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{baseName} ({counter}).pdf");
            counter++;
        }

        return candidate;
    }
}
