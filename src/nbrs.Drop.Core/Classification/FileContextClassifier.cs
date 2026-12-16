using nbrs.Drop.Core.FileSystem;
using nbrs.Drop.Core.Models;

namespace nbrs.Drop.Core.Classification;

/// <summary>
/// Inspects dropped filesystem paths and classifies them into a semantic DroppedContext.
/// </summary>
public static class FileContextClassifier
{
    public static DroppedContext Classify(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return new DroppedContext(DroppedItemKind.Unknown, paths, string.Empty);
        }

        if (paths.Count == 1)
        {
            var path = paths[0];
            if (Directory.Exists(path))
            {
                var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var folderName = Path.GetFileName(trimmed);
                if (string.IsNullOrEmpty(folderName))
                {
                    folderName = trimmed;
                }
                return new DroppedContext(DroppedItemKind.Folder, paths, folderName);
            }

            if (File.Exists(path))
            {
                var ext = Path.GetExtension(path);
                if (FileHelper.IsPdfExtension(ext))
                {
                    return new DroppedContext(DroppedItemKind.SinglePdf, paths, Path.GetFileName(path));
                }

                if (FileHelper.IsImageExtension(ext))
                {
                    return new DroppedContext(DroppedItemKind.Images, paths, Path.GetFileName(path));
                }

                return new DroppedContext(DroppedItemKind.GenericFile, paths, Path.GetFileName(path));
            }

            return new DroppedContext(DroppedItemKind.Unknown, paths, Path.GetFileName(path));
        }

        var existingFiles = paths.Where(File.Exists).ToList();
        if (existingFiles.Count == paths.Count)
        {
            var allPdfs = existingFiles.All(p => FileHelper.IsPdfExtension(Path.GetExtension(p)));
            if (allPdfs)
            {
                return new DroppedContext(DroppedItemKind.MultiplePdfs, paths, $"{paths.Count} ملفات PDF");
            }

            var allImages = existingFiles.All(p => FileHelper.IsImageExtension(Path.GetExtension(p)));
            if (allImages)
            {
                return new DroppedContext(DroppedItemKind.Images, paths, $"{paths.Count} صور");
            }

            var allPdfOrImages = existingFiles.All(p =>
            {
                var ext = Path.GetExtension(p);
                return FileHelper.IsPdfExtension(ext) || FileHelper.IsImageExtension(ext);
            });
            if (allPdfOrImages)
            {
                return new DroppedContext(DroppedItemKind.MixedImagesAndPdf, paths, $"{paths.Count} ملفات (صور + PDF)");
            }
        }

        return new DroppedContext(DroppedItemKind.MultipleFiles, paths, $"{paths.Count} عناصر");
    }
}
