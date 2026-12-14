namespace nbrs.Drop.Core.Models;

/// <summary>
/// Represents the detected category of items dropped onto the floating icon.
/// </summary>
public enum DroppedItemKind
{
    SinglePdf,
    MultipleFiles,
    Images,
    Folder,
    Unknown
}

/// <summary>
/// Describes the current drag-and-drop payload context for the smart vertical menu.
/// </summary>
public sealed record DroppedContext(
    DroppedItemKind Kind,
    IReadOnlyList<string> FilePaths,
    string DisplayName)
{
    public bool AllPdfs =>
        FilePaths.Count > 0 &&
        FilePaths.All(p => string.Equals(Path.GetExtension(p), ".pdf", StringComparison.OrdinalIgnoreCase));

    public static DroppedContext CreateMockPdf(string fileName = "شهادات_التخرج_2026.pdf") =>
        new(DroppedItemKind.SinglePdf, new[] { fileName }, fileName);
}
