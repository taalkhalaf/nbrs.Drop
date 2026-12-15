using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ICSharpCode.SharpZipLib.Zip;
using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.Imaging;
using nbrs.Drop.Engines.Pdf;

namespace nbrs.Drop.Engines.FileSystem;

/// <summary>
/// Local folder automation: password ZIP, auto-sort, folder merge to PDF, flatten, and SHA-256 duplicate cleanup.
/// </summary>
public static class FolderToolsEngine
{
    private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };

    public static string ZipFolder(string folderPath, string? password = null, string? outputZipPath = null, string? customOutputDirectory = null)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        if (SafeFileSystemEnumerator.IsReparsePoint(folderPath))
        {
            throw new InvalidOperationException("لا يُسمح بضغط الروابط الرمزية أو نقاط إعادة التحليل.");
        }

        if (string.IsNullOrEmpty(password))
        {
            return ZipArchiveEngine.CreateZip(new[] { folderPath }, outputZipPath, customOutputDirectory);
        }

        var trimmed = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parentDir = OutputDirectoryHelper.Resolve(trimmed, customOutputDirectory);
        var folderName = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(folderName))
        {
            folderName = "archive";
        }

        var resolvedTarget = string.IsNullOrWhiteSpace(outputZipPath)
            ? ResolveUniqueFilePath(parentDir, folderName, ".zip")
            : outputZipPath;
        var targetZip = Path.GetFullPath(resolvedTarget);

        if (File.Exists(targetZip) || Directory.Exists(targetZip))
        {
            throw new IOException($"الملف الهدف موجود مسبقاً ولا يمكن استبداله: {targetZip}");
        }

        var targetDir = Path.GetDirectoryName(targetZip);
        if (!string.IsNullOrEmpty(targetDir))
        {
            Directory.CreateDirectory(targetDir);
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
        Directory.CreateDirectory(tempDir);
        var tempZipPath = Path.Combine(tempDir, $"nbrs_ezip_{Guid.NewGuid():N}.tmp");

        var entryCount = 0;
        try
        {
            {
                using var fs = new FileStream(tempZipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var zipStream = new ZipOutputStream(fs) { IsStreamOwner = true };
                zipStream.SetLevel(6);
                zipStream.Password = password;

                foreach (var file in SafeFileSystemEnumerator.EnumerateFiles(trimmed, recursive: true))
                {
                    if (string.Equals(file, targetZip, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, tempZipPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var relPath = Path.GetRelativePath(trimmed, file).Replace('\\', '/');
                    var info = new FileInfo(file);
                    var entry = new ZipEntry(relPath)
                    {
                        DateTime = info.LastWriteTime,
                        Size = info.Length,
                        AESKeySize = 256
                    };
                    zipStream.PutNextEntry(entry);

                    using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    input.CopyTo(zipStream);
                    zipStream.CloseEntry();
                    entryCount++;
                }

                zipStream.Close();
            }

            if (entryCount == 0)
            {
                throw new InvalidOperationException("المجلد فارغ ولا يحتوي على ملفات للضغط.");
            }

            File.Move(tempZipPath, targetZip, overwrite: false);
            return targetZip;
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

    public static List<FileMoveRecord> SortFolder(string folderPath, string mode)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        var normalizedRoot = Path.GetFullPath(folderPath);
        var files = SafeFileSystemEnumerator.EnumerateFiles(normalizedRoot, recursive: false).ToList();
        var moves = new List<FileMoveRecord>(files.Count);

        try
        {
            foreach (var file in files)
            {
                string subFolder;
                if (string.Equals(mode, "Date", StringComparison.OrdinalIgnoreCase))
                {
                    var dt = File.GetLastWriteTime(file);
                    subFolder = Path.Combine(dt.ToString("yyyy"), dt.ToString("MM"));
                }
                else
                {
                    subFolder = ClassifyExtension(Path.GetExtension(file));
                }

                var targetDir = Path.Combine(normalizedRoot, subFolder);
                Directory.CreateDirectory(targetDir);

                var baseName = Path.GetFileNameWithoutExtension(file);
                var ext = Path.GetExtension(file);
                var targetPath = ResolveUniqueFilePath(targetDir, baseName, ext);

                File.Move(file, targetPath);
                moves.Add(new FileMoveRecord(file, targetPath));
            }

            return moves;
        }
        catch (Exception ex)
        {
            throw new FolderOperationException($"تعذر إكمال تصنيف المجلد: {ex.Message}", moves, ex);
        }
    }

    public static string MergeFolderToPdf(string folderPath, string? outputPdfPath = null, string? customOutputDirectory = null)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        var mediaFiles = SafeFileSystemEnumerator.EnumerateFiles(folderPath, recursive: false)
            .Where(f => IsPdfOrImage(Path.GetExtension(f)))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (mediaFiles.Count == 0)
        {
            throw new InvalidOperationException("لا يحتوي المجلد على ملفات PDF أو صور للدمج.");
        }

        var trimmed = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parentDir = OutputDirectoryHelper.Resolve(trimmed, customOutputDirectory);
        var folderName = Path.GetFileName(trimmed);
        var targetPdf = string.IsNullOrWhiteSpace(outputPdfPath)
            ? ResolveUniqueFilePath(parentDir, $"{folderName}_مدمج", ".pdf")
            : outputPdfPath;

        var tempPdfs = new List<string>();
        var pdfsToMerge = new List<string>();

        try
        {
            foreach (var file in mediaFiles)
            {
                if (string.Equals(Path.GetExtension(file), ".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    pdfsToMerge.Add(file);
                }
                else
                {
                    var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
                    Directory.CreateDirectory(tempDir);
                    var tempPdf = Path.Combine(tempDir, $"nbrs_fimg_{Guid.NewGuid():N}.pdf");
                    ImageToolsEngine.ImagesToPdf(new[] { file }, tempPdf);
                    tempPdfs.Add(tempPdf);
                    pdfsToMerge.Add(tempPdf);
                }
            }

            if (pdfsToMerge.Count == 1)
            {
                File.Copy(pdfsToMerge[0], targetPdf, overwrite: false);
                return targetPdf;
            }

            return PdfMergeEngine.Merge(pdfsToMerge, targetPdf);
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

    public static List<FileMoveRecord> FlattenFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        var normalizedRoot = Path.GetFullPath(folderPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var nestedFiles = SafeFileSystemEnumerator.EnumerateFiles(normalizedRoot, recursive: true)
            .Where(f => !string.Equals(
                Path.GetDirectoryName(f)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                normalizedRoot,
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        var moves = new List<FileMoveRecord>(nestedFiles.Count);
        try
        {
            foreach (var file in nestedFiles)
            {
                var baseName = Path.GetFileNameWithoutExtension(file);
                var ext = Path.GetExtension(file);
                var targetPath = ResolveUniqueFilePath(normalizedRoot, baseName, ext);

                File.Move(file, targetPath);
                moves.Add(new FileMoveRecord(file, targetPath));
            }

            DeleteEmptySubdirectories(normalizedRoot);
            return moves;
        }
        catch (Exception ex)
        {
            throw new FolderOperationException($"تعذر إكمال تسطيح المجلد: {ex.Message}", moves, ex);
        }
    }

    public static (List<DuplicateGroupInfo> Groups, List<string> EmptyDirectories) ScanDuplicatesAndEmpty(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        var sizeGroups = SafeFileSystemEnumerator.EnumerateFiles(folderPath, recursive: true)
            .Select(f => new FileInfo(f))
            .Where(fi => fi.Exists && fi.Length > 0)
            .GroupBy(fi => fi.Length)
            .Where(g => g.Count() >= 2);

        var duplicateGroups = new List<DuplicateGroupInfo>();
        foreach (var sizeGroup in sizeGroups)
        {
            var hashed = new List<(string FullName, string Hash)>();
            foreach (var fi in sizeGroup)
            {
                var hash = TryComputeSha256(fi.FullName);
                if (hash is not null)
                {
                    hashed.Add((fi.FullName, hash));
                }
            }

            var hashGroups = hashed
                .GroupBy(x => x.Hash)
                .Where(g => g.Count() >= 2);

            foreach (var hg in hashGroups)
            {
                duplicateGroups.Add(new DuplicateGroupInfo(
                    hg.Key,
                    sizeGroup.Key,
                    hg.Select(x => x.FullName).OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToList()));
            }
        }

        var emptyDirs = SafeFileSystemEnumerator.EnumerateDirectories(folderPath, recursive: true)
            .Where(d => !SafeFileSystemEnumerator.IsReparsePoint(d) && !Directory.EnumerateFileSystemEntries(d).Any())
            .OrderByDescending(d => d.Length)
            .ToList();

        return (duplicateGroups, emptyDirs);
    }

    public static (int RecycledFiles, int DeletedDirectories) CleanDuplicatesAndEmpty(
        IReadOnlyList<DuplicateCleanGroup> groups,
        IReadOnlyList<string> emptyDirs)
    {
        var recycledCount = 0;
        var allScheduledForRecycle = new HashSet<string>(
            groups.SelectMany(g => g.FilesToRecycle ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(Path.GetFullPath),
            StringComparer.OrdinalIgnoreCase);

        var processedCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            if (string.IsNullOrWhiteSpace(group.KeeperFilePath) || group.FilesToRecycle is not { Count: > 0 })
            {
                continue;
            }

            var keeperFull = Path.GetFullPath(group.KeeperFilePath);
            if (allScheduledForRecycle.Contains(keeperFull))
            {
                continue;
            }

            foreach (var rawCandidate in group.FilesToRecycle)
            {
                if (string.IsNullOrWhiteSpace(rawCandidate))
                {
                    continue;
                }

                var candidateFull = Path.GetFullPath(rawCandidate);
                if (string.Equals(candidateFull, keeperFull, StringComparison.OrdinalIgnoreCase) ||
                    !processedCandidates.Add(candidateFull))
                {
                    continue;
                }

                if (!File.Exists(candidateFull) || SafeFileSystemEnumerator.IsReparsePoint(candidateFull))
                {
                    continue;
                }

                // Re-verify the chosen keeper file still exists and its SHA-256 matches right before recycling each duplicate
                if (!File.Exists(keeperFull) || SafeFileSystemEnumerator.IsReparsePoint(keeperFull))
                {
                    break;
                }

                var keeperHash = TryComputeSha256(keeperFull);
                if (string.IsNullOrEmpty(keeperHash))
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(group.ExpectedSha256) &&
                    !string.Equals(keeperHash, group.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                var candidateHash = TryComputeSha256(candidateFull);
                if (string.IsNullOrEmpty(candidateHash) ||
                    !string.Equals(keeperHash, candidateHash, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (SendToRecycleBin(candidateFull) && !File.Exists(candidateFull))
                {
                    recycledCount++;
                }
            }
        }

        var deletedDirsCount = 0;
        foreach (var dir in emptyDirs
                     .Where(d => !string.IsNullOrWhiteSpace(d))
                     .Select(Path.GetFullPath)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.Exists(dir) || SafeFileSystemEnumerator.IsReparsePoint(dir))
                {
                    continue;
                }

                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                    if (!Directory.Exists(dir))
                    {
                        deletedDirsCount++;
                    }
                }
            }
            catch (IOException)
            {
                // Skip locked or non-empty directory
            }
            catch (UnauthorizedAccessException)
            {
                // Skip inaccessible directory
            }
        }

        return (recycledCount, deletedDirsCount);
    }

    private static string? TryComputeSha256(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var hash = SHA256.HashData(stream);
            return Convert.ToHexString(hash);
        }
        catch
        {
            return null;
        }
    }

    private static void DeleteEmptySubdirectories(string rootPath)
    {
        foreach (var dir in SafeFileSystemEnumerator.EnumerateDirectories(rootPath, recursive: true)
                     .OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.Exists(dir) &&
                    !SafeFileSystemEnumerator.IsReparsePoint(dir) &&
                    !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup of empty directories
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort cleanup of empty directories
            }
        }
    }

    private static string ClassifyExtension(string ext)
    {
        if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
            return "PDF";
        if (ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase) ||
            ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".ico", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".svg", StringComparison.OrdinalIgnoreCase))
            return "صور";
        if (ext.Equals(".doc", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".xls", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".ppt", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".pptx", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".csv", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".txt", StringComparison.OrdinalIgnoreCase))
            return "أوفيس";
        if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".rar", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".7z", StringComparison.OrdinalIgnoreCase))
            return "مضغوطات";
        return "أخرى";
    }

    private static bool IsPdfOrImage(string ext) =>
        string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase) ||
        ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);

    private static string ResolveUniqueFilePath(string directory, string baseName, string extension)
    {
        var candidate = Path.Combine(directory, $"{baseName}{extension}");
        var counter = 2;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{baseName} ({counter}){extension}");
            counter++;
        }

        return candidate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public nint hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    private static bool SendToRecycleBin(string path)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = 3, // FO_DELETE
            pFrom = path + "\0\0",
            fFlags = 0x0040 | 0x0010 | 0x0004 // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT
        };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
    }
}
