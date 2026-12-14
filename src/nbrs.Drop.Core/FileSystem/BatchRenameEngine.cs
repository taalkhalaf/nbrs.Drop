using nbrs.Drop.Core.Templates;

namespace nbrs.Drop.Core.FileSystem;

public sealed record BatchRenamePreviewItem(
    string SourcePath,
    string OldFileName,
    string NewFileName,
    string TargetPath);

/// <summary>
/// Generates safe batch rename previews and applies them atomically without overwriting existing files.
/// </summary>
public static class BatchRenameEngine
{
    public static List<BatchRenamePreviewItem> BuildPreview(
        IReadOnlyList<string> filePaths,
        string? prefix,
        string? suffix,
        bool includeDate,
        bool includeSequentialNumber,
        int startNumber = 1)
    {
        var dateTag = DateTime.Now.ToString("yyyy-MM-dd");
        var results = new List<BatchRenamePreviewItem>(filePaths.Count);
        var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < filePaths.Count; i++)
        {
            var sourcePath = filePaths[i];
            var dir = Path.GetDirectoryName(sourcePath) ?? string.Empty;
            var oldName = Path.GetFileName(sourcePath);
            var baseName = Path.GetFileNameWithoutExtension(sourcePath);
            var ext = Path.GetExtension(sourcePath);

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(prefix))
            {
                parts.Add(prefix.Trim());
            }

            if (includeDate)
            {
                parts.Add(dateTag);
            }

            parts.Add(baseName);

            if (!string.IsNullOrWhiteSpace(suffix))
            {
                parts.Add(suffix.Trim());
            }

            if (includeSequentialNumber)
            {
                parts.Add((startNumber + i).ToString("D2"));
            }

            var combinedBase = SmartNamingTemplate.Format(null, string.Join("_", parts), i + 1);
            var targetPath = ResolveUniqueTargetPath(dir, combinedBase, ext, sourcePath, usedPaths);
            var newName = Path.GetFileName(targetPath);

            results.Add(new BatchRenamePreviewItem(sourcePath, oldName, newName, targetPath));
        }

        return results;
    }

    public static int Apply(IReadOnlyList<BatchRenamePreviewItem> items)
    {
        var renamedCount = 0;
        foreach (var item in items)
        {
            if (string.Equals(item.SourcePath, item.TargetPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.Exists(item.SourcePath) && !File.Exists(item.TargetPath))
            {
                File.Move(item.SourcePath, item.TargetPath);
                renamedCount++;
            }
        }

        return renamedCount;
    }

    private static string ResolveUniqueTargetPath(
        string directory,
        string baseName,
        string extension,
        string sourcePath,
        HashSet<string> usedPaths)
    {
        var candidate = Path.Combine(directory, $"{baseName}{extension}");
        var counter = 2;

        while (true)
        {
            var isSameAsSelf = string.Equals(candidate, sourcePath, StringComparison.OrdinalIgnoreCase);
            if (usedPaths.Add(candidate) && (isSameAsSelf || !File.Exists(candidate)))
            {
                return candidate;
            }

            candidate = Path.Combine(directory, $"{baseName} ({counter}){extension}");
            counter++;
        }
    }
}
