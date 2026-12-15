using System.IO.Enumeration;

namespace nbrs.Drop.Engines.FileSystem;

/// <summary>
/// Enumerates files and directories safely while automatically skipping symbolic links and reparse points.
/// </summary>
internal static class SafeFileSystemEnumerator
{
    private const FileAttributes ExcludedAttributes =
        FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;

    public static bool IsReparsePoint(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true;
        }
    }

    public static IEnumerable<string> EnumerateFiles(string directoryPath, bool recursive)
    {
        if (!Directory.Exists(directoryPath) || IsReparsePoint(directoryPath))
        {
            return Enumerable.Empty<string>();
        }

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = recursive,
            AttributesToSkip = ExcludedAttributes
        };

        return new FileSystemEnumerable<string>(
            directoryPath,
            (ref FileSystemEntry entry) => entry.ToFullPath(),
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                !entry.IsDirectory && (entry.Attributes & ExcludedAttributes) == 0,
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                (entry.Attributes & ExcludedAttributes) == 0
        };
    }

    public static IEnumerable<string> EnumerateDirectories(string directoryPath, bool recursive)
    {
        if (!Directory.Exists(directoryPath) || IsReparsePoint(directoryPath))
        {
            return Enumerable.Empty<string>();
        }

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = recursive,
            AttributesToSkip = ExcludedAttributes
        };

        return new FileSystemEnumerable<string>(
            directoryPath,
            (ref FileSystemEntry entry) => entry.ToFullPath(),
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                entry.IsDirectory && (entry.Attributes & ExcludedAttributes) == 0,
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                (entry.Attributes & ExcludedAttributes) == 0
        };
    }
}
