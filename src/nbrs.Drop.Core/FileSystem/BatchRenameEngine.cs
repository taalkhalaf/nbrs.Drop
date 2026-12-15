using nbrs.Drop.Core.Ipc;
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
        var existingByDir = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < filePaths.Count; i++)
        {
            var sourcePath = filePaths[i];
            var dir = Path.GetDirectoryName(sourcePath) ?? string.Empty;
            if (!existingByDir.TryGetValue(dir, out var existingInDir))
            {
                existingInDir = Directory.Exists(dir)
                    ? new HashSet<string>(Directory.EnumerateFiles(dir), StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                existingByDir[dir] = existingInDir;
            }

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
            var targetPath = ResolveUniqueTargetPath(dir, combinedBase, ext, sourcePath, usedPaths, existingInDir);
            var newName = Path.GetFileName(targetPath);

            results.Add(new BatchRenamePreviewItem(sourcePath, oldName, newName, targetPath));
        }

        return results;
    }

    public static List<FileMoveRecord> Apply(IReadOnlyList<BatchRenamePreviewItem> items)
    {
        var applied = new List<FileMoveRecord>();
        foreach (var item in items)
        {
            if (string.Equals(item.SourcePath, item.TargetPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.Exists(item.SourcePath) && !File.Exists(item.TargetPath))
            {
                try
                {
                    File.Move(item.SourcePath, item.TargetPath);
                    applied.Add(new FileMoveRecord(item.SourcePath, item.TargetPath));
                }
                catch (IOException)
                {
                    // Skip locked files without losing undo for already-renamed files
                }
                catch (UnauthorizedAccessException)
                {
                    // Skip inaccessible files
                }
            }
        }

        return applied;
    }

    private static string ResolveUniqueTargetPath(
        string directory,
        string baseName,
        string extension,
        string sourcePath,
        HashSet<string> usedPaths,
        HashSet<string> existingInDir)
    {
        var candidate = Path.Combine(directory, $"{baseName}{extension}");
        var counter = 2;

        while (true)
        {
            var isSameAsSelf = string.Equals(candidate, sourcePath, StringComparison.OrdinalIgnoreCase);
            if (usedPaths.Add(candidate) && (isSameAsSelf || !existingInDir.Contains(candidate)))
            {
                return candidate;
            }

            candidate = Path.Combine(directory, $"{baseName} ({counter}){extension}");
            counter++;
        }
    }
}
