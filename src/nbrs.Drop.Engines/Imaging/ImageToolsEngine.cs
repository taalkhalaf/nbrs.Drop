using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.FileSystem;
using OpenCvSharp;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace nbrs.Drop.Engines.Imaging;

/// <summary>
/// Local image conversion, resizing, EXIF stripping, and Image-to-PDF merging using SkiaSharp.
/// </summary>
public static class ImageToolsEngine
{
    public static List<string> ConvertFormat(IReadOnlyList<string> inputPaths, string format, int quality = 90, string? customOutputDirectory = null)
    {
        var lower = format.ToLowerInvariant();
        if (lower is not ("jpg" or "jpeg" or "png" or "webp" or "ico" or "bmp"))
        {
            throw new InvalidOperationException($"صيغة غير مدعومة: {format}");
        }

        var ext = lower switch
        {
            "jpg" => ".jpg",
            "jpeg" => ".jpeg",
            "png" => ".png",
            "webp" => ".webp",
            "ico" => ".ico",
            "bmp" => ".bmp",
            _ => ".jpg"
        };

        var outputs = new List<string>(inputPaths.Count);
        foreach (var path in inputPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("الصورة غير موجودة.", path);
            }

            var dir = OutputDirectoryHelper.Resolve(path, customOutputDirectory);
            var baseName = Path.GetFileNameWithoutExtension(path);
            var outPath = ResolveUniquePath(dir, baseName, ext);

            using var bitmap = DecodeOrientedBitmap(path);
            SaveBitmapByExtension(bitmap, outPath, ext, quality);
            outputs.Add(outPath);
        }

        return outputs;
    }

    public static List<string> Resize(
        IReadOnlyList<string> inputPaths,
        string mode,
        int customWidth = 0,
        int customHeight = 0,
        int quality = 90,
        string? customOutputDirectory = null)
    {
        var outputs = new List<string>(inputPaths.Count);
        foreach (var path in inputPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("الصورة غير موجودة.", path);
            }

            using var bitmap = DecodeOrientedBitmap(path);
            int targetW;
            int targetH;

            if (string.Equals(mode, "50%", StringComparison.OrdinalIgnoreCase))
            {
                targetW = Math.Max(1, bitmap.Width / 2);
                targetH = Math.Max(1, bitmap.Height / 2);
            }
            else if (string.Equals(mode, "1080px", StringComparison.OrdinalIgnoreCase))
            {
                targetW = Math.Min(1080, bitmap.Width);
                targetH = Math.Max(1, (int)Math.Round(bitmap.Height * ((double)targetW / bitmap.Width)));
            }
            else
            {
                if (customWidth <= 0 && customHeight <= 0)
                {
                    throw new InvalidOperationException("يرجى تحديد العرض أو الارتفاع المطلوب.");
                }

                if (customWidth > 0 && customHeight > 0)
                {
                    targetW = customWidth;
                    targetH = customHeight;
                }
                else if (customWidth > 0)
                {
                    targetW = customWidth;
                    targetH = Math.Max(1, (int)Math.Round(bitmap.Height * ((double)targetW / bitmap.Width)));
                }
                else
                {
                    targetH = customHeight;
                    targetW = Math.Max(1, (int)Math.Round(bitmap.Width * ((double)targetH / bitmap.Height)));
                }
            }

            using var resized = bitmap.Resize(new SKImageInfo(targetW, targetH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                ?? throw new InvalidOperationException("تعذر تغيير أبعاد الصورة.");

            var dir = OutputDirectoryHelper.Resolve(path, customOutputDirectory);
            var baseName = Path.GetFileNameWithoutExtension(path);
            var outExt = ResolvePreservedOutputExtension(Path.GetExtension(path));

            var outPath = ResolveUniquePath(dir, $"{baseName}_مصغرة", outExt);
            SaveBitmapByExtension(resized, outPath, outExt, quality);
            outputs.Add(outPath);
        }

        return outputs;
    }

    public static List<string> StripExif(IReadOnlyList<string> inputPaths, string? customOutputDirectory = null)
    {
        var outputs = new List<string>(inputPaths.Count);
        foreach (var path in inputPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("الصورة غير موجودة.", path);
            }

            // Decoding to raw pixels and re-encoding drops all EXIF/IPTC/XMP metadata while preserving format
            using var bitmap = DecodeOrientedBitmap(path);
            var dir = OutputDirectoryHelper.Resolve(path, customOutputDirectory);
            var baseName = Path.GetFileNameWithoutExtension(path);
            var outExt = ResolvePreservedOutputExtension(Path.GetExtension(path));

            var outPath = ResolveUniquePath(dir, $"{baseName}_بدون_بيانات", outExt);
            SaveBitmapByExtension(bitmap, outPath, outExt, quality: 92);
            outputs.Add(outPath);
        }

        return outputs;
    }

    public static List<string> Compress(
        IReadOnlyList<string> inputPaths,
        string level = "Medium",
        string? customOutputDirectory = null)
    {
        var quality = level switch
        {
            "High" => 60,
            "Low" => 88,
            _ => 78
        };

        var outputs = new List<string>(inputPaths.Count);
        foreach (var path in inputPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("الصورة غير موجودة.", path);
            }

            using var bitmap = DecodeOrientedBitmap(path);
            var dir = OutputDirectoryHelper.Resolve(path, customOutputDirectory);
            var baseName = Path.GetFileNameWithoutExtension(path);
            var outExt = ResolvePreservedOutputExtension(Path.GetExtension(path));
            var outPath = ResolveUniquePath(dir, $"{baseName}_مضغوطة", outExt);

            if (outExt == ".png")
            {
                SavePngMaxCompression(bitmap, outPath);
            }
            else
            {
                SaveBitmapByExtension(bitmap, outPath, outExt, quality);
            }

            outputs.Add(outPath);
        }

        return outputs;
    }

    public static List<string> RotateOrFlip(
        IReadOnlyList<string> inputPaths,
        int rotationDegrees,
        string? flipMode = null,
        string? customOutputDirectory = null)
    {
        var normDeg = ((rotationDegrees % 360) + 360) % 360;
        var flipH = string.Equals(flipMode, "FlipH", StringComparison.OrdinalIgnoreCase);
        var flipV = string.Equals(flipMode, "FlipV", StringComparison.OrdinalIgnoreCase);

        var outputs = new List<string>(inputPaths.Count);
        foreach (var path in inputPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("الصورة غير موجودة.", path);
            }

            using var bitmap = DecodeOrientedBitmap(path);
            var swapDims = normDeg is 90 or 270;
            var targetW = swapDims ? bitmap.Height : bitmap.Width;
            var targetH = swapDims ? bitmap.Width : bitmap.Height;

            using var transformed = new SKBitmap(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(transformed))
            using (var image = SKImage.FromBitmap(bitmap))
            {
                canvas.Translate(targetW / 2f, targetH / 2f);
                if (flipH) canvas.Scale(-1, 1);
                if (flipV) canvas.Scale(1, -1);
                if (normDeg != 0) canvas.RotateDegrees(normDeg);
                canvas.Translate(-bitmap.Width / 2f, -bitmap.Height / 2f);
                canvas.DrawImage(image, new SKPoint(0, 0), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }

            var dir = OutputDirectoryHelper.Resolve(path, customOutputDirectory);
            var baseName = Path.GetFileNameWithoutExtension(path);
            var outExt = ResolvePreservedOutputExtension(Path.GetExtension(path));
            var outPath = ResolveUniquePath(dir, $"{baseName}_معدلة", outExt);
            SaveBitmapByExtension(transformed, outPath, outExt, 92);
            outputs.Add(outPath);
        }

        return outputs;
    }

    public static string Crop(
        string inputPath,
        NormalizedRect cropRect,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException("الصورة غير موجودة.", inputPath);
        }

        using var bitmap = DecodeOrientedBitmap(inputPath);
        var x = Math.Clamp((int)Math.Round(cropRect.X * bitmap.Width), 0, Math.Max(0, bitmap.Width - 1));
        var y = Math.Clamp((int)Math.Round(cropRect.Y * bitmap.Height), 0, Math.Max(0, bitmap.Height - 1));
        var w = Math.Clamp((int)Math.Round(cropRect.Width * bitmap.Width), 1, bitmap.Width - x);
        var h = Math.Clamp((int)Math.Round(cropRect.Height * bitmap.Height), 1, bitmap.Height - y);

        using var cropped = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(cropped))
        using (var image = SKImage.FromBitmap(bitmap))
        {
            canvas.DrawImage(
                image,
                new SKRect(x, y, x + w, y + h),
                new SKRect(0, 0, w, h),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }

        var dir = OutputDirectoryHelper.Resolve(inputPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var outExt = ResolvePreservedOutputExtension(Path.GetExtension(inputPath));
        var outPath = ResolveUniquePath(dir, $"{baseName}_مقصوصة", outExt);
        SaveBitmapByExtension(cropped, outPath, outExt, 92);
        return outPath;
    }

    public static string BlurRegions(
        string inputPath,
        IReadOnlyList<NormalizedRect> regions,
        string style = "Gaussian",
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException("الصورة غير موجودة.", inputPath);
        }

        if (regions.Count == 0)
        {
            throw new InvalidOperationException("يرجى تحديد منطقة واحدة على الأقل للطمس.");
        }

        using var bitmap = DecodeOrientedBitmap(inputPath);
        using var mat = BitmapToBgraMat(bitmap);

        foreach (var reg in regions)
        {
            var x = Math.Clamp((int)Math.Round(reg.X * mat.Width), 0, Math.Max(0, mat.Width - 1));
            var y = Math.Clamp((int)Math.Round(reg.Y * mat.Height), 0, Math.Max(0, mat.Height - 1));
            var w = Math.Clamp((int)Math.Round(reg.Width * mat.Width), 1, mat.Width - x);
            var h = Math.Clamp((int)Math.Round(reg.Height * mat.Height), 1, mat.Height - y);
            var roiRect = new Rect(x, y, w, h);

            using var roi = new Mat(mat, roiRect);
            if (string.Equals(style, "SolidBlack", StringComparison.OrdinalIgnoreCase))
            {
                roi.SetTo(new Scalar(15, 15, 15, 255));
            }
            else if (string.Equals(style, "Pixelate", StringComparison.OrdinalIgnoreCase))
            {
                var pxW = Math.Max(2, w / 14);
                var pxH = Math.Max(2, h / 14);
                using var tiny = new Mat();
                Cv2.Resize(roi, tiny, new Size(pxW, pxH), 0, 0, InterpolationFlags.Area);
                Cv2.Resize(tiny, roi, new Size(w, h), 0, 0, InterpolationFlags.Nearest);
            }
            else
            {
                var kSize = Math.Max(25, (Math.Min(w, h) / 3) | 1);
                if (kSize % 2 == 0) kSize++;
                kSize = Math.Min(kSize, 99);
                Cv2.GaussianBlur(roi, roi, new Size(kSize, kSize), 0);
            }
        }

        using var resultBitmap = BgraMatToBitmap(mat);
        var dir = OutputDirectoryHelper.Resolve(inputPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var outExt = ResolvePreservedOutputExtension(Path.GetExtension(inputPath));
        var outPath = ResolveUniquePath(dir, $"{baseName}_مطموسة", outExt);
        SaveBitmapByExtension(resultBitmap, outPath, outExt, 92);
        return outPath;
    }

    public static List<string> ApplyWatermark(
        IReadOnlyList<string> inputPaths,
        ImageWatermarkOptions options,
        string? customOutputDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(options.Text))
        {
            throw new InvalidOperationException("يرجى إدخال نص العلامة المائية.");
        }

        using var matchedTypeface = SKFontManager.Default.MatchCharacter('أ');
        var typeface = matchedTypeface ?? SKTypeface.Default;
        using var shaper = new SKShaper(typeface);
        var wmText = options.Text.Trim();

        var outputs = new List<string>(inputPaths.Count);
        foreach (var path in inputPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("الصورة غير موجودة.", path);
            }

            using var bitmap = DecodeOrientedBitmap(path);
            using var canvas = new SKCanvas(bitmap);

            var fontSize = Math.Clamp(Math.Min(bitmap.Width, bitmap.Height) * 0.065f, 18f, 120f);
            using var font = new SKFont(typeface, fontSize);
            var alpha = (byte)Math.Clamp((int)Math.Round(options.Opacity * 255f), 20, 240);
            using var paint = new SKPaint
            {
                Color = new SKColor(255, 255, 255, alpha),
                IsAntialias = true
            };
            using var shadowPaint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, (byte)(alpha / 2)),
                IsAntialias = true
            };

            var shaped = shaper.Shape(wmText, font);
            var textW = shaped.Width;

            if (string.Equals(options.Position, "Tile", StringComparison.OrdinalIgnoreCase))
            {
                var stepX = Math.Max(textW + 60f, bitmap.Width / 3f);
                var stepY = Math.Max(fontSize * 3.2f, bitmap.Height / 4f);
                for (var y = stepY * 0.5f; y < bitmap.Height; y += stepY)
                {
                    for (var x = stepX * 0.5f; x < bitmap.Width; x += stepX)
                    {
                        canvas.Save();
                        canvas.Translate(x, y);
                        canvas.RotateDegrees(options.AngleDegrees);
                        canvas.DrawShapedText(shaper, wmText, -textW / 2f + 2f, fontSize / 3f + 2f, SKTextAlign.Left, font, shadowPaint);
                        canvas.DrawShapedText(shaper, wmText, -textW / 2f, fontSize / 3f, SKTextAlign.Left, font, paint);
                        canvas.Restore();
                    }
                }
            }
            else
            {
                var (cx, cy, angle) = options.Position switch
                {
                    "BottomRight" => (Math.Max(textW / 2f + 24f, bitmap.Width - textW / 2f - 28f), bitmap.Height - fontSize * 0.8f - 20f, 0f),
                    "BottomLeft" => (textW / 2f + 28f, bitmap.Height - fontSize * 0.8f - 20f, 0f),
                    _ => (bitmap.Width / 2f, bitmap.Height / 2f, options.AngleDegrees)
                };

                canvas.Save();
                canvas.Translate(cx, cy);
                if (Math.Abs(angle) > 0.1f) canvas.RotateDegrees(angle);
                canvas.DrawShapedText(shaper, wmText, -textW / 2f + 2f, fontSize / 3f + 2f, SKTextAlign.Left, font, shadowPaint);
                canvas.DrawShapedText(shaper, wmText, -textW / 2f, fontSize / 3f, SKTextAlign.Left, font, paint);
                canvas.Restore();
            }

            var dir = OutputDirectoryHelper.Resolve(path, customOutputDirectory);
            var baseName = Path.GetFileNameWithoutExtension(path);
            var outExt = ResolvePreservedOutputExtension(Path.GetExtension(path));
            var outPath = ResolveUniquePath(dir, $"{baseName}_موسومة", outExt);
            SaveBitmapByExtension(bitmap, outPath, outExt, 92);
            outputs.Add(outPath);
        }

        return outputs;
    }

    private static void SavePngMaxCompression(SKBitmap bitmap, string outPath)
    {
        using var mat = BitmapToBgraMat(bitmap);
        Cv2.ImEncode(".png", mat, out var pngBytes, new ImageEncodingParam(ImwriteFlags.PngCompression, 9));
        File.WriteAllBytes(outPath, pngBytes);
    }

    private static Mat BitmapToBgraMat(SKBitmap bitmap)
    {
        var mat = new Mat(bitmap.Height, bitmap.Width, MatType.CV_8UC4);
        var bytes = bitmap.GetPixelSpan().ToArray();
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, mat.Data, bytes.Length);
        return mat;
    }

    private static SKBitmap BgraMatToBitmap(Mat mat)
    {
        var bitmap = new SKBitmap(mat.Width, mat.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bytes = new byte[mat.Rows * mat.Cols * 4];
        System.Runtime.InteropServices.Marshal.Copy(mat.Data, bytes, 0, bytes.Length);
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        return bitmap;
    }

    public static string ImagesToPdf(IReadOnlyList<string> inputPaths, string? outputPdfPath = null, string? customOutputDirectory = null)
    {
        if (inputPaths.Count == 0)
        {
            throw new InvalidOperationException("لا توجد صور للدمج.");
        }

        var firstDir = OutputDirectoryHelper.Resolve(inputPaths[0], customOutputDirectory);
        var baseName = inputPaths.Count == 1
            ? Path.GetFileNameWithoutExtension(inputPaths[0])
            : $"صور_مدمجة_{DateTime.Now:yyyyMMdd}";

        var targetPath = string.IsNullOrWhiteSpace(outputPdfPath)
            ? ResolveUniquePath(firstDir, baseName, ".pdf")
            : outputPdfPath;

        try
        {
            using var doc = SKDocument.CreatePdf(targetPath);
            foreach (var path in inputPaths)
            {
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException("الصورة غير موجودة.", path);
                }

                using var skBitmap = DecodeOrientedBitmap(path);
                const float pageW = 595f;
                var pageH = pageW * ((float)skBitmap.Height / skBitmap.Width);

                using var canvas = doc.BeginPage(pageW, pageH);
                using var skImage = SKImage.FromBitmap(skBitmap);
                canvas.DrawImage(
                    skImage,
                    new SKRect(0, 0, pageW, pageH),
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

    /// <summary>
    /// Preserves the original image extension whenever possible (including .bmp, .png, .webp, .jpg, .jpeg, .ico),
    /// falling back to lossless .png only for formats without a direct single-frame encoder (such as .gif).
    /// </summary>
    private static string ResolvePreservedOutputExtension(string? originalExtension)
    {
        var ext = (originalExtension ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".png" => ".png",
            ".webp" => ".webp",
            ".jpg" => ".jpg",
            ".jpeg" => ".jpeg",
            ".bmp" => ".bmp",
            ".ico" => ".ico",
            _ => ".png"
        };
    }

    private static void SaveBitmapByExtension(SKBitmap bitmap, string outPath, string extension, int quality)
    {
        var ext = extension.ToLowerInvariant();
        switch (ext)
        {
            case ".bmp":
                SaveAsBmp(bitmap, outPath);
                break;
            case ".ico":
                SaveAsIco(bitmap, outPath);
                break;
            case ".png":
                SaveBitmap(bitmap, outPath, SKEncodedImageFormat.Png, 100);
                break;
            case ".webp":
                SaveBitmap(bitmap, outPath, SKEncodedImageFormat.Webp, Math.Clamp(quality, 30, 100));
                break;
            case ".jpg":
            case ".jpeg":
                using (var flattened = FlattenOnWhiteIfNeeded(bitmap))
                {
                    SaveBitmap(flattened ?? bitmap, outPath, SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 30, 100));
                }
                break;
            default:
                SaveBitmap(bitmap, outPath, SKEncodedImageFormat.Png, 100);
                break;
        }
    }

    private static SKBitmap DecodeOrientedBitmap(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null)
        {
            return DecodeWithOpenCvFallback(path);
        }

        var info = codec.Info;
        var raw = new SKBitmap(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var result = codec.GetPixels(raw.Info, raw.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
        {
            raw.Dispose();
            throw new InvalidOperationException($"تعذر فك ترميز الصورة: {Path.GetFileName(path)}");
        }

        var origin = codec.EncodedOrigin;
        if (origin == SKEncodedOrigin.TopLeft || origin == SKEncodedOrigin.Default)
        {
            return raw;
        }

        try
        {
            var rotated90 = origin is SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftBottom
                or SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightBottom;

            var targetW = rotated90 ? raw.Height : raw.Width;
            var targetH = rotated90 ? raw.Width : raw.Height;

            var oriented = new SKBitmap(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(oriented);
            using var image = SKImage.FromBitmap(raw);

            switch (origin)
            {
                case SKEncodedOrigin.TopRight:
                    canvas.Scale(-1, 1, targetW / 2f, targetH / 2f);
                    break;
                case SKEncodedOrigin.BottomRight:
                    canvas.RotateDegrees(180, targetW / 2f, targetH / 2f);
                    break;
                case SKEncodedOrigin.BottomLeft:
                    canvas.Scale(1, -1, targetW / 2f, targetH / 2f);
                    break;
                case SKEncodedOrigin.LeftTop:
                    canvas.Translate(0, targetH);
                    canvas.Scale(1, -1);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.RightTop:
                    canvas.Translate(targetW, 0);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.RightBottom:
                    canvas.Translate(targetW, 0);
                    canvas.Scale(-1, 1);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.LeftBottom:
                    canvas.Translate(0, targetH);
                    canvas.RotateDegrees(270);
                    break;
            }

            canvas.DrawImage(image, new SKPoint(0, 0), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            return oriented;
        }
        finally
        {
            raw.Dispose();
        }
    }

    private static SKBitmap DecodeWithOpenCvFallback(string path)
    {
        using var mat = Cv2.ImDecode(File.ReadAllBytes(path), ImreadModes.Unchanged);
        if (mat.Empty())
        {
            throw new InvalidOperationException($"تعذر قراءة الصورة: {Path.GetFileName(path)}");
        }

        using var bgra = new Mat();
        if (mat.Channels() == 4)
        {
            mat.CopyTo(bgra);
        }
        else if (mat.Channels() == 1)
        {
            Cv2.CvtColor(mat, bgra, ColorConversionCodes.GRAY2BGRA);
        }
        else
        {
            Cv2.CvtColor(mat, bgra, ColorConversionCodes.BGR2BGRA);
        }

        var bitmap = new SKBitmap(bgra.Width, bgra.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var bytes = new byte[bgra.Rows * bgra.Cols * 4];
        System.Runtime.InteropServices.Marshal.Copy(bgra.Data, bytes, 0, bytes.Length);
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        return bitmap;
    }

    private static SKBitmap? FlattenOnWhiteIfNeeded(SKBitmap source)
    {
        if (source.AlphaType == SKAlphaType.Opaque)
        {
            return null;
        }

        var flattened = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(flattened);
        canvas.Clear(SKColors.White);
        using var img = SKImage.FromBitmap(source);
        canvas.DrawImage(img, new SKPoint(0, 0), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        return flattened;
    }

    private static void SaveBitmap(SKBitmap bitmap, string outPath, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException($"تعذر ترميز الصورة بالصيغة المطلوبة ({format}).");
        using var fs = File.Create(outPath);
        data.SaveTo(fs);
    }

    private static void SaveAsBmp(SKBitmap bitmap, string outPath)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("أبعاد صورة الـ BMP غير صالحة.");
        }

        var pixels = bitmap.Pixels;
        var hasAlpha = false;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].Alpha < 255)
            {
                hasAlpha = true;
                break;
            }
        }

        var bitsPerPixel = (ushort)(hasAlpha ? 32 : 24);
        var bytesPerPixel = hasAlpha ? 4 : 3;
        var rowBytes = width * bytesPerPixel;
        var stride = (rowBytes + 3) & ~3;
        var pixelDataSize = stride * height;
        var fileSize = 54 + pixelDataSize;

        using var fs = File.Create(outPath);
        using var writer = new BinaryWriter(fs);

        // BITMAPFILEHEADER (14 bytes)
        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write((uint)fileSize);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((uint)54);

        // BITMAPINFOHEADER (40 bytes)
        writer.Write((uint)40);
        writer.Write(width);
        writer.Write(height); // Bottom-up standard DIB
        writer.Write((ushort)1);
        writer.Write(bitsPerPixel);
        writer.Write((uint)0); // BI_RGB uncompressed
        writer.Write((uint)pixelDataSize);
        writer.Write(2835); // ~72 DPI horizontal
        writer.Write(2835); // ~72 DPI vertical
        writer.Write((uint)0);
        writer.Write((uint)0);

        var rowBuffer = new byte[stride];
        for (var y = height - 1; y >= 0; y--)
        {
            Array.Clear(rowBuffer, 0, stride);
            var rowOffset = y * width;
            var dst = 0;

            if (hasAlpha)
            {
                for (var x = 0; x < width; x++)
                {
                    var c = pixels[rowOffset + x];
                    rowBuffer[dst++] = c.Blue;
                    rowBuffer[dst++] = c.Green;
                    rowBuffer[dst++] = c.Red;
                    rowBuffer[dst++] = c.Alpha;
                }
            }
            else
            {
                for (var x = 0; x < width; x++)
                {
                    var c = pixels[rowOffset + x];
                    rowBuffer[dst++] = c.Blue;
                    rowBuffer[dst++] = c.Green;
                    rowBuffer[dst++] = c.Red;
                }
            }

            writer.Write(rowBuffer);
        }
    }

    private static void SaveAsIco(SKBitmap bitmap, string outPath)
    {
        SKBitmap? resized = null;
        var target = bitmap;
        if (bitmap.Width > 256 || bitmap.Height > 256)
        {
            var scale = Math.Min(256.0 / bitmap.Width, 256.0 / bitmap.Height);
            var w = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
            var h = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
            resized = bitmap.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            if (resized is not null)
            {
                target = resized;
            }
        }

        try
        {
            using var image = SKImage.FromBitmap(target);
            using var pngData = image.Encode(SKEncodedImageFormat.Png, 100);
            var pngBytes = pngData.ToArray();

            using var fs = File.Create(outPath);
            using var writer = new BinaryWriter(fs);

            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write((byte)(target.Width >= 256 ? 0 : target.Width));
            writer.Write((byte)(target.Height >= 256 ? 0 : target.Height));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(pngBytes.Length);
            writer.Write(22);
            writer.Write(pngBytes);
        }
        finally
        {
            resized?.Dispose();
        }
    }

    private static string ResolveUniquePath(string directory, string baseName, string extension)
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
}
