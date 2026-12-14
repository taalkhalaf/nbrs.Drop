using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.FileSystem;
using QPdfNet;
using QPdfNet.Enums;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Reorders, deletes, and rotates PDF pages using QPDF.
/// </summary>
public static class PdfOrganizeEngine
{
    public static string Organize(
        string inputPdfPath,
        IReadOnlyList<OrganizePageInstruction> pages,
        string? outputFilePath = null,
        string? customOutputDirectory = null)
    {
        if (!File.Exists(inputPdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", inputPdfPath);
        }

        if (pages.Count == 0)
        {
            throw new InvalidOperationException("يجب الإبقاء على صفحة واحدة على الأقل.");
        }

        var dir = OutputDirectoryHelper.Resolve(inputPdfPath, customOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var targetPath = string.IsNullOrWhiteSpace(outputFilePath)
            ? PdfPathHelper.ResolveUniqueFilePath(dir, $"{baseName}_منظم", ".pdf")
            : outputFilePath;

        var job = new Job().Empty();
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            job.Pages(inputPdfPath, page.PageNumber.ToString());

            var normalizedRot = ((page.RotationDegrees % 360) + 360) % 360;
            var rotation = normalizedRot switch
            {
                90 => Rotation.Rotate90,
                180 => Rotation.Rotate180,
                270 => Rotation.Rotate270,
                _ => Rotation.NotSet
            };

            if (rotation != Rotation.NotSet)
            {
                job.Rotate(rotation, (i + 1).ToString());
            }
        }

        var exitCode = job.OutputFile(targetPath).Run(out var err);
        if (exitCode != ExitCode.Success && exitCode != ExitCode.WarningsWereFoundFileProcessed)
        {
            throw new InvalidOperationException($"فشل تنظيم الصفحات: {err}");
        }

        return targetPath;
    }
}
