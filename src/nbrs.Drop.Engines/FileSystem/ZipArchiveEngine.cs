using System.IO.Compression;

namespace nbrs.Drop.Engines.FileSystem;

/// <summary>
/// Compresses multiple files into a single ZIP archive next to the first file.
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
        var parentDir = OutputDirectoryHelper.Resolve(firstPath, customOutputDirectory);
        var baseName = inputPaths.Count == 1
            ? Path.GetFileNameWithoutExtension(firstPath)
            : $"ملفات_مضغوطة_{DateTime.Now:yyyyMMdd}";

        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "archive";
        }

        var targetZipPath = string.IsNullOrWhiteSpace(outputZipPath)
            ? ResolveUniqueZipPath(parentDir, baseName)
            : outputZipPath;

        var entryCount = 0;
        var recurse = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
        try
        {
            using var archive = ZipFile.Open(targetZipPath, ZipArchiveMode.Create);
            var usedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in inputPaths)
            {
                if (File.Exists(path) && !string.Equals(path, targetZipPath, StringComparison.OrdinalIgnoreCase))
                {
                    var entryName = ResolveUniqueEntryName(Path.GetFileName(path), usedEntryNames);
                    archive.CreateEntryFromFile(path, entryName, CompressionLevel.Optimal);
                    entryCount++;
                }
                else if (Directory.Exists(path))
                {
                    var rootFolderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    foreach (var file in Directory.EnumerateFiles(path, "*", recurse))
                    {
                        if (string.Equals(file, targetZipPath, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var relative = Path.GetRelativePath(path, file);
                        var desired = string.IsNullOrEmpty(rootFolderName) ? relative : Path.Combine(rootFolderName, relative);
                        var entryName = ResolveUniqueEntryName(desired, usedEntryNames);
                        archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                        entryCount++;
                    }
                }
            }

            if (entryCount == 0)
            {
                archive.Dispose();
                throw new InvalidOperationException("لا توجد ملفات صالحة للضغط.");
            }

            return targetZipPath;
        }
        catch
        {
            try { if (File.Exists(targetZipPath)) File.Delete(targetZipPath); } catch { }
            throw;
        }
    }

    private static string ResolveUniqueZipPath(string directory, string baseName)
    {
        var candidate = Path.Combine(directory, $"{baseName}.zip");
        var suffix = 2;
        while (File.Exists(candidate))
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
