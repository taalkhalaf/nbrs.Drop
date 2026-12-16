using nbrs.Drop.Core.FileSystem;

namespace nbrs.Drop.Core.Models;

/// <summary>
/// Represents the detected category of items dropped onto the floating icon.
/// </summary>
public enum DroppedItemKind
{
    SinglePdf,
    MultiplePdfs,
    Images,
    Folder,
    MixedImagesAndPdf,
    GenericFile,
    MultipleFiles,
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
        FilePaths.All(p => FileHelper.IsPdfExtension(Path.GetExtension(p)));

    public bool AllImages =>
        FilePaths.Count > 0 &&
        FilePaths.All(p => FileHelper.IsImageExtension(Path.GetExtension(p)));

    public bool HasImagesAndPdfs =>
        Kind == DroppedItemKind.MixedImagesAndPdf ||
        (FilePaths.Count >= 2 &&
         FilePaths.All(p =>
         {
             var ext = Path.GetExtension(p);
             return FileHelper.IsPdfExtension(ext) || FileHelper.IsImageExtension(ext);
         }) &&
         FilePaths.Any(p => FileHelper.IsPdfExtension(Path.GetExtension(p))) &&
         FilePaths.Any(p => FileHelper.IsImageExtension(Path.GetExtension(p))));

    public bool SupportsAutoZip =>
        Kind is DroppedItemKind.SinglePdf or DroppedItemKind.Images;

    public string BadgeLabel => Kind switch
    {
        DroppedItemKind.SinglePdf => "ملف PDF",
        DroppedItemKind.MultiplePdfs => $"{FilePaths.Count} ملفات PDF",
        DroppedItemKind.Images => FilePaths.Count == 1 ? "صورة واحدة" : $"{FilePaths.Count} صور",
        DroppedItemKind.Folder => "مجلد",
        DroppedItemKind.MixedImagesAndPdf => "صور + PDF",
        DroppedItemKind.GenericFile => "ملف عام",
        DroppedItemKind.MultipleFiles => $"{FilePaths.Count} ملفات",
        _ => "Drop"
    };
}
