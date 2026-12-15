using System.IO.Compression;

namespace nbrs.Drop.Engines.FileSystem;

/// <summary>
/// Compresses multiple files or folders into a single ZIP archive safely via a task-scoped temporary file.
/// </summary>
public static class ZipArchiveEngine
{
    public static string CreateZip(IReadOnlyList<string> inputPaths, string? outputZipPath = null, string? customOutputDirectory = null)
    {
        if (inputPaths.Count == 0)
        {
            throw new InvalidOperationException("لا توجد ملفات للضغط.");
        }

        var firstPath = inputPaths[0];
        var trimmedFirst = firstPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parentDir = OutputDirectoryHelper.Resolve(firstPath, customOutputDirectory);
        var baseName = inputPaths.Count == 1
            ? Path.GetFileNameWithoutExtension(trimmedFirst)
            : $"ملفات_مضغوطة_{DateTime.Now:yyyyMMdd}";

        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "archive";
        }

        var resolvedTarget = string.IsNullOrWhiteSpace(outputZipPath)
            ? ResolveUniqueZipPath(parentDir, baseName)
            : outputZipPath;
        var targetZipPath = Path.GetFullPath(resolvedTarget);

        if (File.Exists(targetZipPath) || Directory.Exists(targetZipPath))
        {
            throw new IOException($"الملف الهدف موجود مسبقاً ولا يمكن استبداله: {targetZipPath}");
        }

        var targetDir = Path.GetDirectoryName(targetZipPath);
        if (!string.IsNullOrEmpty(targetDir))
        {
            Directory.CreateDirectory(targetDir);
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
        Directory.CreateDirectory(tempDir);
        var tempZipPath = Path.Combine(tempDir, $"nbrs_zip_{Guid.NewGuid():N}.tmp");

        var entryCount = 0;
        try
        {
            {
                using var tempStream = new FileStream(tempZipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                using var archive = new ZipArchive(tempStream, ZipArchiveMode.Create, leaveOpen: false);
                var usedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var rawPath in inputPaths)
                {
                    if (string.IsNullOrWhiteSpace(rawPath))
                    {
                        continue;
                    }

                    var path = Path.GetFullPath(rawPath);
                    if (SafeFileSystemEnumerator.IsReparsePoint(path))
                    {
                        continue;
                    }

                    if (File.Exists(path) &&
                        !string.Equals(path, targetZipPath, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(path, tempZipPath, StringComparison.OrdinalIgnoreCase))
                    {
                        var entryName = ResolveUniqueEntryName(Path.GetFileName(path), usedEntryNames);
                        archive.CreateEntryFromFile(path, entryName, CompressionLevel.Optimal);
                        entryCount++;
                    }
                    else if (Directory.Exists(path))
                    {
                        var trimmedRoot = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        var rootFolderName = Path.GetFileName(trimmedRoot);
                        foreach (var file in SafeFileSystemEnumerator.EnumerateFiles(trimmedRoot, recursive: true))
                        {
                            if (string.Equals(file, targetZipPath, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(file, tempZipPath, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            var relative = Path.GetRelativePath(trimmedRoot, file);
                            var desired = string.IsNullOrEmpty(rootFolderName) ? relative : Path.Combine(rootFolderName, relative);
                            var entryName = ResolveUniqueEntryName(desired, usedEntryNames);
                            archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                            entryCount++;
                        }
                    }
                }
            }

            if (entryCount == 0)
            {
                throw new InvalidOperationException("لا توجد ملفات صالحة للضغط.");
            }

            File.Move(tempZipPath, targetZipPath, overwrite: false);
            return targetZipPath;
        }
        catch
        {
            try
            {
                if (File.Exists(tempZipPath))
                {
                    File.Delete(tempZipPath);
                }
            }
            catch
            {
                // Ignore temp cleanup failure
            }

            throw;
        }
    }

    private static string ResolveUniqueZipPath(string directory, string baseName)
    {
        var candidate = Path.Combine(directory, $"{baseName}.zip");
        var suffix = 2;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{baseName} ({suffix}).zip");
            suffix++;
        }

        return candidate;
    }

    private static string ResolveUniqueEntryName(string desiredName, HashSet<string> used)
    {
        if (used.Add(desiredName))
        {
            return desiredName;
        }

        var dir = Path.GetDirectoryName(desiredName) ?? string.Empty;
        var nameWithoutExt = Path.GetFileNameWithoutExtension(desiredName);
        var ext = Path.GetExtension(desiredName);
        var suffix = 2;

        while (true)
        {
            var candidateName = $"{nameWithoutExt} ({suffix}){ext}";
            var fullEntry = string.IsNullOrEmpty(dir) ? candidateName : Path.Combine(dir, candidateName);
            if (used.Add(fullEntry))
            {
                return fullEntry;
            }
            suffix++;
        }
    }
}
