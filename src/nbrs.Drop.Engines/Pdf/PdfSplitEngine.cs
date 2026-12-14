using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Core.Templates;
using QPdfNet;
using QPdfNet.Enums;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Splits selected pages of a PDF into individual PDF files using QPDF with safe duplicate-name handling.
/// </summary>
public static class PdfSplitEngine
{
    public static List<string> SplitPages(
        string inputPdfPath,
        string outputDirectory,
        IReadOnlyList<SplitPageInstruction> pages)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF الأصلي غير موجود.", inputPdfPath);
        }

        Directory.CreateDirectory(outputDirectory);

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var createdFiles = new List<string>(pages.Count);

        foreach (var page in pages)
        {
            var safeBaseName = SmartNamingTemplate.Format(null, page.DesiredName, page.PageNumber);
            var outputPath = ResolveUniqueOutputPath(outputDirectory, safeBaseName, usedNames);

            var job = new Job();
            var exitCode = job
                .Empty()
                .Pages(inputPdfPath, page.PageNumber.ToString())
                .OutputFile(outputPath)
                .Run(out var errorOutput);

            if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
            {
                throw new InvalidOperationException(
                    $"فشل تقسيم الصفحة {page.PageNumber}: {errorOutput}");
            }

            createdFiles.Add(outputPath);
        }

        return createdFiles;
    }

    private static string ResolveUniqueOutputPath(
        string outputDirectory,
        string baseName,
        HashSet<string> usedNames)
    {
        var candidateName = baseName;
        var suffix = 2;

        while (true)
        {
            var candidatePath = Path.Combine(outputDirectory, $"{candidateName}.pdf");
            if (usedNames.Add(candidateName) && !File.Exists(candidatePath))
            {
                return candidatePath;
            }

            candidateName = $"{baseName} ({suffix})";
            suffix++;
        }
    }
}
