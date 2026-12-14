namespace nbrs.Drop.Engines.FileSystem;

internal static class OutputDirectoryHelper
{
    public static string Resolve(string fallbackFileOrFolderPath, string? customOutputDirectory)
    {
        if (!string.IsNullOrWhiteSpace(customOutputDirectory) && Directory.Exists(customOutputDirectory))
        {
            return customOutputDirectory;
        }

        var trimmed = fallbackFileOrFolderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetDirectoryName(trimmed) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }
}
