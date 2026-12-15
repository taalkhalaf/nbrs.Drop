using nbrs.Drop.Engines.FileSystem;
using SkiaSharp;

namespace nbrs.Drop.Engines.Imaging;

/// <summary>
/// Local image conversion, resizing, EXIF stripping, and Image-to-PDF merging using SkiaSharp.
/// </summary>
public static class ImageToolsEngine
{
    public static List<string> ConvertFormat(IReadOnlyList<string> inputPaths, string format, int quality = 90, string? customOutputDirectory = null)
    {
        var lower = format.ToLowerInvariant();
        if (lower is not ("jpg" or "jpeg" or "png" or "webp" or "ico"))
        {
            throw new InvalidOperationException($"صيغة غير مدعومة: {format}");
        }

        var ext = lower switch
        {
            "jpg" or "jpeg" => ".jpg",
            "png" => ".png",
            "webp" => ".webp",
            "ico" => ".ico",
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
            if (ext == ".ico")
            {
                SaveAsIco(bitmap, outPath);
            }
            else
            {
                var skFormat = ext switch
                {
                    ".png" => SKEncodedImageFormat.Png,
                    ".webp" => SKEncodedImageFormat.Webp,
                    _ => SKEncodedImageFormat.Jpeg
                };
                SaveBitmap(bitmap, outPath, skFormat, ext == ".png" ? 100 : Math.Clamp(quality, 30, 100));
            }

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
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var skFormat = ext switch
            {
                ".png" => SKEncodedImageFormat.Png,
                ".webp" => SKEncodedImageFormat.Webp,
                _ => SKEncodedImageFormat.Jpeg
            };
            var outExt = skFormat == SKEncodedImageFormat.Png ? ".png" : (skFormat == SKEncodedImageFormat.Webp ? ".webp" : ".jpg");

            var outPath = ResolveUniquePath(dir, $"{baseName}_مصغرة", outExt);
            SaveBitmap(resized, outPath, skFormat, outExt == ".png" ? 100 : Math.Clamp(quality, 30, 100));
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

            // Decoding to raw pixels and re-encoding drops all EXIF/IPTC/XMP metadata
            using var bitmap = DecodeOrientedBitmap(path);
            var dir = OutputDirectoryHelper.Resolve(path, customOutputDirectory);
            var baseName = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var skFormat = ext switch
            {
                ".png" => SKEncodedImageFormat.Png,
                ".webp" => SKEncodedImageFormat.Webp,
                _ => SKEncodedImageFormat.Jpeg
            };
            var outExt = skFormat == SKEncodedImageFormat.Png ? ".png" : (skFormat == SKEncodedImageFormat.Webp ? ".webp" : ".jpg");

            var outPath = ResolveUniquePath(dir, $"{baseName}_بدون_بيانات", outExt);
            SaveBitmap(bitmap, outPath, skFormat, outExt == ".png" ? 100 : 92);
            outputs.Add(outPath);
        }

        return outputs;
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

    private static SKBitmap DecodeOrientedBitmap(string path)
    {
        using var codec = SKCodec.Create(path)
            ?? throw new InvalidOperationException($"تعذر قراءة الصورة: {Path.GetFileName(path)}");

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

    private static void SaveBitmap(SKBitmap bitmap, string outPath, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        using var fs = File.Create(outPath);
        data.SaveTo(fs);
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
