using nbrs.Drop.Core.FileSystem;
using nbrs.Drop.Engines.FileSystem;
using nbrs.Drop.Engines.Imaging;
using QPdfNet;
using QPdfNet.Enums;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Merges multiple PDF files (and optional image files) into a single PDF document using QPDF.
/// </summary>
public static class PdfMergeEngine
{
    public static string Merge(IReadOnlyList<string> inputPaths, string? outputFilePath = null, string? customOutputDirectory = null)
    {
        if (inputPaths.Count < 2)
        {
            throw new InvalidOperationException("يجب توفر ملفين على الأقل للدمج.");
        }

        foreach (var path in inputPaths)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("تعذر العثور على أحد الملفات المحددة.", path);
            }
        }

        var firstDir = OutputDirectoryHelper.Resolve(inputPaths[0], customOutputDirectory);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? ResolveUniquePdfPath(firstDir, $"{Path.GetFileNameWithoutExtension(inputPaths[0])}_مدمج")
            : outputFilePath;

        var tempPdfs = new List<string>();
        var pdfsToMerge = new List<string>(inputPaths.Count);

        try
        {
            foreach (var path in inputPaths)
            {
                var ext = Path.GetExtension(path);
                if (FileHelper.IsPdfExtension(ext))
                {
                    pdfsToMerge.Add(path);
                }
                else if (FileHelper.IsImageExtension(ext))
                {
                    var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
                    Directory.CreateDirectory(tempDir);
                    var tempPdf = Path.Combine(tempDir, $"nbrs_mimg_{Guid.NewGuid():N}.pdf");
                    ImageToolsEngine.ImagesToPdf(new[] { path }, tempPdf);
                    tempPdfs.Add(tempPdf);
                    pdfsToMerge.Add(tempPdf);
                }
                else
                {
                    throw new InvalidOperationException($"نوع الملف غير مدعوم في دمج PDF: {Path.GetFileName(path)}");
                }
            }

            var job = new Job().Empty();
            foreach (var pdfPath in pdfsToMerge)
            {
                job.Pages(pdfPath, "1-z");
            }

            var exitCode = job.OutputFile(targetPath).Run(out var errorOutput);
            if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
            {
                throw new InvalidOperationException($"فشل دمج الملفات: {errorOutput}");
            }

            return targetPath;
        }
        finally
        {
            foreach (var temp in tempPdfs)
            {
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch
                {
                    // Ignore temp cleanup
                }
            }
        }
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
