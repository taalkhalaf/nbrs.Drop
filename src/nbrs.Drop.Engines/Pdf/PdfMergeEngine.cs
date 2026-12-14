using nbrs.Drop.Engines.FileSystem;
using QPdfNet;
using QPdfNet.Enums;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Merges multiple PDF files into a single PDF document using QPDF.
/// </summary>
public static class PdfMergeEngine
{
    public static string Merge(IReadOnlyList<string> inputPdfPaths, string? outputFilePath = null, string? customOutputDirectory = null)
    {
        if (inputPdfPaths.Count < 2)
        {
            throw new InvalidOperationException("يجب توفر ملفي PDF على الأقل للدمج.");
        }

        foreach (var path in inputPdfPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("تعذر العثور على أحد ملفات الـ PDF.", path);
            }
        }

        var firstDir = OutputDirectoryHelper.Resolve(inputPdfPaths[0], customOutputDirectory);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? ResolveUniquePdfPath(firstDir, $"{Path.GetFileNameWithoutExtension(inputPdfPaths[0])}_مدمج")
            : outputFilePath;

        var job = new Job().Empty();
        foreach (var path in inputPdfPaths)
        {
            job.Pages(path, "1-z");
        }

        var exitCode = job.OutputFile(targetPath).Run(out var errorOutput);
        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"فشل دمج ملفات الـ PDF: {errorOutput}");
        }

        return targetPath;
    }

    private static string ResolveUniquePdfPath(string directory, string baseName)
    {
        var candidate = Path.Combine(directory, $"{baseName}.pdf");
        var suffix = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{baseName} ({suffix}).pdf");
            suffix++;
        }

        return candidate;
    }
}
