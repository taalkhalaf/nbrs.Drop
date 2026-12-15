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
    private static readonly EnumerationOptions SafeRecurseOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true
    };

    public static string ZipFolder(string folderPath, string? password = null, string? outputZipPath = null, string? customOutputDirectory = null)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        if (string.IsNullOrEmpty(password))
        {
            return ZipArchiveEngine.CreateZip(new[] { folderPath }, outputZipPath, customOutputDirectory);
        }

        var trimmed = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parentDir = OutputDirectoryHelper.Resolve(trimmed, customOutputDirectory);
        var folderName = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(folderName))
        {
            folderName = "archive";
        }
        var targetZip = string.IsNullOrWhiteSpace(outputZipPath)
            ? ResolveUniqueFilePath(parentDir, folderName, ".zip")
            : outputZipPath;

        var entryCount = 0;
        try
        {
            using var fs = File.Create(targetZip);
            using var zipStream = new ZipOutputStream(fs);
            zipStream.SetLevel(6);
            zipStream.Password = password;

            foreach (var file in Directory.EnumerateFiles(trimmed, "*", SafeRecurseOptions))
            {
                if (string.Equals(file, targetZip, StringComparison.OrdinalIgnoreCase))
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

            zipStream.IsStreamOwner = true;
            zipStream.Close();

            if (entryCount == 0)
            {
                throw new InvalidOperationException("المجلد فارغ ولا يحتوي على ملفات للضغط.");
            }

            return targetZip;
        }
        catch
        {
            try { if (File.Exists(targetZip)) File.Delete(targetZip); } catch { }
            throw;
        }
    }

    public static List<FileMoveRecord> SortFolder(string folderPath, string mode)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        var files = Directory.GetFiles(folderPath, "*", SearchOption.TopDirectoryOnly);
        var moves = new List<FileMoveRecord>(files.Length);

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

            var targetDir = Path.Combine(folderPath, subFolder);
            Directory.CreateDirectory(targetDir);

            var baseName = Path.GetFileNameWithoutExtension(file);
            var ext = Path.GetExtension(file);
            var targetPath = ResolveUniqueFilePath(targetDir, baseName, ext);

            try
            {
                File.Move(file, targetPath);
                moves.Add(new FileMoveRecord(file, targetPath));
            }
            catch (IOException)
            {
                // Skip locked files without aborting remaining moves
            }
            catch (UnauthorizedAccessException)
            {
                // Skip inaccessible files
            }
        }

        return moves;
    }

    public static string MergeFolderToPdf(string folderPath, string? outputPdfPath = null, string? customOutputDirectory = null)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        var mediaFiles = Directory.EnumerateFiles(folderPath, "*", SearchOption.TopDirectoryOnly)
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

        var nestedFiles = Directory.EnumerateFiles(folderPath, "*", SafeRecurseOptions)
            .Where(f => !string.Equals(Path.GetDirectoryName(f), folderPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            .ToList();

        var moves = new List<FileMoveRecord>(nestedFiles.Count);
        foreach (var file in nestedFiles)
        {
            var baseName = Path.GetFileNameWithoutExtension(file);
            var ext = Path.GetExtension(file);
            var targetPath = ResolveUniqueFilePath(folderPath, baseName, ext);
            try
            {
                File.Move(file, targetPath);
                moves.Add(new FileMoveRecord(file, targetPath));
            }
            catch (IOException)
            {
                // Skip locked files
            }
            catch (UnauthorizedAccessException)
            {
                // Skip inaccessible files
            }
        }

        DeleteEmptySubdirectories(folderPath);
        return moves;
    }

    public static (List<DuplicateGroupInfo> Groups, List<string> EmptyDirectories) ScanDuplicatesAndEmpty(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException("المجلد غير موجود.");
        }

        var sizeGroups = Directory.EnumerateFiles(folderPath, "*", SafeRecurseOptions)
            .Select(f => new FileInfo(f))
            .Where(fi => fi.Length > 0)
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

        var emptyDirs = Directory.EnumerateDirectories(folderPath, "*", SafeRecurseOptions)
            .Where(d => !Directory.EnumerateFileSystemEntries(d).Any())
            .OrderByDescending(d => d.Length)
            .ToList();

        return (duplicateGroups, emptyDirs);
    }

    public static int CleanDuplicatesAndEmpty(
        IReadOnlyList<string> filesToRecycle,
        IReadOnlyList<string> emptyDirs)
    {
        var recycledCount = 0;
        foreach (var file in filesToRecycle)
        {
            if (File.Exists(file) && SendToRecycleBin(file))
            {
                recycledCount++;
            }
        }

        foreach (var dir in emptyDirs.OrderByDescending(d => d.Length))
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir, recursive: false);
            }
        }

        return recycledCount;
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
        foreach (var dir in Directory.EnumerateDirectories(rootPath, "*", SafeRecurseOptions)
                     .OrderByDescending(d => d.Length))
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir, recursive: false);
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
        while (File.Exists(candidate))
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
