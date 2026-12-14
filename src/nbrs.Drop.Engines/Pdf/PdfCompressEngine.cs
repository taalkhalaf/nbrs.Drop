using nbrs.Drop.Engines.FileSystem;
using QPdfNet;
using QPdfNet.Enums;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Compresses PDF files using QPDF stream compression and optional image recompression.
/// </summary>
public static class PdfCompressEngine
{
    public static string Compress(string inputPdfPath, string level, string? outputFilePath = null, string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var suffixLabel = level switch
        {
            "High" => "مضغوط_عال",
            "Medium" => "مضغوط_متوسط",
            _ => "مضغوط_خفيف"
        };

        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_{suffixLabel}", ".pdf")
            : outputFilePath;

        var job = new Job()
            .InputFile(inputPdfPath)
            .CompressStreams(true)
            .StreamData(StreamData.Compress)
            .ObjectStreams(ObjectStreams.Generate)
            .RecompressFlate()
            .CompressionLevel(9);

        if (string.Equals(level, "Medium", StringComparison.OrdinalIgnoreCase))
        {
            job.OptimizeImages()
               .JpegQualityLevel(65);
        }
        else if (string.Equals(level, "High", StringComparison.OrdinalIgnoreCase))
        {
            job.OptimizeImages()
               .JpegQualityLevel(35)
               .OiMinWidth(64)
               .OiMinHeight(64)
               .RemoveMetadata()
               .RemoveUnreferencedResources(AutoYesNo.Yes);
        }

        var exitCode = job.OutputFile(targetPath).Run(out var err);
        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"فشل ضغط الملف: {err}");
        }

        return targetPath;
    }
}

internal static class PdfPathHelper
{
    public static string ResolveUniqueFilePath(string directory, string baseName, string extension)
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
