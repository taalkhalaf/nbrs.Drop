using nbrs.Drop.Core.Models;

namespace nbrs.Drop.Core.Classification;

/// <summary>
/// Inspects dropped filesystem paths and classifies them into a DroppedContext.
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
                return new DroppedContext(DroppedItemKind.Folder, paths, Path.GetFileName(path));
            }

            if (File.Exists(path))
            {
                var ext = Path.GetExtension(path);
                if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    return new DroppedContext(DroppedItemKind.SinglePdf, paths, Path.GetFileName(path));
                }

                if (IsImageExtension(ext))
                {
                    return new DroppedContext(DroppedItemKind.Images, paths, Path.GetFileName(path));
                }
            }

            return new DroppedContext(DroppedItemKind.Unknown, paths, Path.GetFileName(path));
        }

        var allImages = paths.All(p => File.Exists(p) && IsImageExtension(Path.GetExtension(p)));
        return new DroppedContext(
            allImages ? DroppedItemKind.Images : DroppedItemKind.MultipleFiles,
            paths,
            $"{paths.Count} عناصر");
    }

    private static bool IsImageExtension(string ext) =>
        ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
}
