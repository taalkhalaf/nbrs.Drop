using System.Text;
using nbrs.Drop.Engines.Pdf;
using OpenCvSharp;
using SkiaSharp;
using Tesseract;

namespace nbrs.Drop.Engines.Imaging;

/// <summary>
/// High-accuracy offline OCR engine combining OpenCV image enhancement with Tesseract 5 (Arabic + English).
/// </summary>
public static class OcrEngineService
{
    public static string RecognizeImageFile(string imagePath, string languages = "ara+eng")
    {
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("الصورة غير موجودة.", imagePath);
        }

        var enhancedBytes = PreprocessImageToPngBytes(imagePath);
        return RecognizePngBytes(enhancedBytes, languages);
    }

    public static string RecognizePdfFile(string pdfPath, string languages = "ara+eng")
    {
        if (!File.Exists(pdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", pdfPath);
        }

        var tessDataDir = ResolveTessDataDirectory();
        var langSpec = NormalizeLanguages(languages, tessDataDir);
        using var engine = new TesseractEngine(tessDataDir, langSpec, EngineMode.Default);

        using var pdfRenderer = new PdfThumbnailEngine();
        var pageCount = pdfRenderer.OpenDocument(pdfPath);
        var sb = new StringBuilder();

        for (var i = 0; i < pageCount; i++)
        {
            var bmpBytes = pdfRenderer.RenderPageThumbnailBmp(i, maxWidth: 1800);
            using var rawMat = Cv2.ImDecode(bmpBytes, ImreadModes.Grayscale);
            var enhancedBytes = EnhanceGrayMatToPngBytes(rawMat, upscaleIfSmall: false);

            using var pix = Pix.LoadFromMemory(enhancedBytes);
            using var page = engine.Process(pix);
            var text = (page.GetText() ?? string.Empty).Trim();

            if (pageCount > 1)
            {
                sb.AppendLine($"--- صفحة {i + 1} ---");
            }
            sb.AppendLine(string.IsNullOrWhiteSpace(text) ? "(لم يتم العثور على نص في هذه الصفحة)" : text);
            if (pageCount > 1)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().Trim();
    }

    public static byte[] PreprocessImageToPngBytes(string imagePath)
    {
        using var raw = DecodeGrayMat(imagePath);
        return EnhanceGrayMatToPngBytes(raw, upscaleIfSmall: true);
    }

    private static string RecognizePngBytes(byte[] pngBytes, string languages)
    {
        var tessDataDir = ResolveTessDataDirectory();
        var langSpec = NormalizeLanguages(languages, tessDataDir);

        using var engine = new TesseractEngine(tessDataDir, langSpec, EngineMode.Default);
        using var pix = Pix.LoadFromMemory(pngBytes);
        using var page = engine.Process(pix);
        return (page.GetText() ?? string.Empty).Trim();
    }

    private static Mat DecodeGrayMat(string imagePath)
    {
        var raw = Cv2.ImDecode(File.ReadAllBytes(imagePath), ImreadModes.Grayscale);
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
        var gray = new Mat();
        Cv2.CvtColor(bgra, gray, ColorConversionCodes.BGRA2GRAY);
        return gray;
    }

    private static byte[] EnhanceGrayMatToPngBytes(Mat gray, bool upscaleIfSmall)
    {
        using var working = new Mat();
        if (upscaleIfSmall && gray.Width < 1600)
        {
            var scale = Math.Min(2.2, 2000.0 / Math.Max(1, gray.Width));
            if (scale > 1.15)
            {
                Cv2.Resize(gray, working, new Size(0, 0), scale, scale, InterpolationFlags.Cubic);
            }
            else
            {
                gray.CopyTo(working);
            }
        }
        else
        {
            gray.CopyTo(working);
        }

        // Mild edge-preserving denoise + local contrast enhancement (CLAHE) + unsharp mask sharpening
        using var denoised = new Mat();
        Cv2.BilateralFilter(working, denoised, d: 5, sigmaColor: 35, sigmaSpace: 35);

        using var clahe = Cv2.CreateCLAHE(clipLimit: 2.0, tileGridSize: new Size(8, 8));
        using var contrasted = new Mat();
        clahe.Apply(denoised, contrasted);

        using var blurred = new Mat();
        Cv2.GaussianBlur(contrasted, blurred, new Size(0, 0), sigmaX: 1.4);
        using var sharpened = new Mat();
        Cv2.AddWeighted(contrasted, 1.45, blurred, -0.45, 0, sharpened);

        Cv2.ImEncode(".png", sharpened, out var pngBytes);
        return pngBytes;
    }

    private static string ResolveTessDataDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidate = Path.Combine(baseDir, "tessdata");
        if (Directory.Exists(candidate) && Directory.EnumerateFiles(candidate, "*.traineddata").Any())
        {
            return candidate;
        }

        // Dev layout fallback
        var dir = new DirectoryInfo(baseDir);
        while (dir is not null)
        {
            var devCandidate = Path.Combine(dir.FullName, "src", "nbrs.Drop.Worker", "tessdata");
            if (Directory.Exists(devCandidate) && Directory.EnumerateFiles(devCandidate, "*.traineddata").Any())
            {
                return devCandidate;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("تعذر العثور على مجلد بيانات اللغة (tessdata) لمحرك Tesseract OCR.");
    }

    private static string NormalizeLanguages(string requested, string tessDataDir)
    {
        var parts = (requested ?? "ara+eng")
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(lang => File.Exists(Path.Combine(tessDataDir, $"{lang}.traineddata")))
            .ToList();

        if (parts.Count > 0)
        {
            return string.Join("+", parts);
        }

        if (File.Exists(Path.Combine(tessDataDir, "ara.traineddata"))) return "ara";
        if (File.Exists(Path.Combine(tessDataDir, "eng.traineddata"))) return "eng";
        throw new FileNotFoundException("لم يتم العثور على ملفات اللغة (ara.traineddata / eng.traineddata) في tessdata.");
    }
}
