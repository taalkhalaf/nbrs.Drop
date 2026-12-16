using System.IO;

namespace nbrs.Drop.Core.Ipc;

public sealed record SplitPageInstruction(int PageNumber, string DesiredName);

public sealed record OrganizePageInstruction(int PageNumber, int RotationDegrees);

public sealed record ScanPoint(double X, double Y);

public sealed record NormalizedRect(double X, double Y, double Width, double Height);

public sealed record PdfPageRegion(int PageNumber, NormalizedRect Rect);

public sealed record ImageWatermarkOptions(
    string? Text,
    float Opacity = 0.35f,
    float AngleDegrees = -30f,
    string Position = "BottomRight");

public sealed record PdfSignaturePlacement(
    int PageNumber,
    string SignaturePngPath,
    NormalizedRect Rect);

public static class ScanGeometryHelper
{
    /// <summary>
    /// Transforms normalized 4-point crop coordinates [TopLeft, TopRight, BottomRight, BottomLeft]
    /// under a 90-degree clockwise image rotation while preserving clockwise corner order.
    /// </summary>
    public static void RotateCorners90Clockwise(IList<ScanPoint> corners)
    {
        if (corners.Count != 4)
        {
            return;
        }

        static ScanPoint RotatePoint(ScanPoint p) =>
            new(Math.Clamp(1.0 - p.Y, 0.0, 1.0), Math.Clamp(p.X, 0.0, 1.0));

        var c0 = corners[0];
        var c1 = corners[1];
        var c2 = corners[2];
        var c3 = corners[3];

        corners[0] = RotatePoint(c3);
        corners[1] = RotatePoint(c0);
        corners[2] = RotatePoint(c1);
        corners[3] = RotatePoint(c2);
    }
}

public sealed record ScanPageSpec(
    string ImagePath,
    List<ScanPoint> Corners,
    string Filter,
    int RotationDegrees);

public sealed record DuplicateFileEntry(string FullPath, long SizeBytes);

public sealed record DuplicateGroupInfo(string Sha256Hash, long SizeBytes, List<string> FilePaths);

public sealed record DuplicateCleanGroup(
    string KeeperFilePath,
    string ExpectedSha256,
    List<string> FilesToRecycle);

public sealed record FileMoveRecord(string SourcePath, string TargetPath);

public sealed class FolderOperationException : IOException
{
    public List<FileMoveRecord> MovedFiles { get; }

    public FolderOperationException(string message, IEnumerable<FileMoveRecord> movedFiles, Exception? innerException = null)
        : base(message, innerException)
    {
        MovedFiles = movedFiles.ToList();
    }
}

public sealed class WatermarkOptions
{
    public string? WatermarkText { get; set; }
    public float Opacity { get; set; } = 0.28f;
    public float AngleDegrees { get; set; } = -35f;
    public bool AddPageNumbers { get; set; }
    public bool UseArabicIndicDigits { get; set; } = true;
    public string PageNumberPosition { get; set; } = "BottomCenter";
}

public sealed class WorkerRequest
{
    public string Id { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public string? FilePath { get; set; }
    public List<string>? InputFiles { get; set; }
    public int PageIndex { get; set; }
    public int MaxWidth { get; set; } = 340;
    public string? OutputDirectory { get; set; }
    public string? CustomOutputDirectory { get; set; }
    public string? OutputFilePath { get; set; }
    public List<SplitPageInstruction>? SplitPages { get; set; }
    public List<OrganizePageInstruction>? OrganizePages { get; set; }
    public string? CompressionLevel { get; set; }
    public string? ImageFormat { get; set; }
    public string? ResizeMode { get; set; }
    public int CustomWidth { get; set; }
    public int CustomHeight { get; set; }
    public string? SecurityAction { get; set; }
    public string? Password { get; set; }
    public string? OwnerPassword { get; set; }
    public WatermarkOptions? Watermark { get; set; }
    public ScanPageSpec? ScanPage { get; set; }
    public List<ScanPageSpec>? ScanPages { get; set; }
    public string? SortMode { get; set; }
    public string? OcrLanguage { get; set; }
    public int RotationDegrees { get; set; }
    public string? FlipMode { get; set; }
    public NormalizedRect? CropRect { get; set; }
    public List<NormalizedRect>? BlurRegions { get; set; }
    public string? BlurStyle { get; set; }
    public ImageWatermarkOptions? ImageWatermark { get; set; }
    public PdfSignaturePlacement? SignaturePlacement { get; set; }
    public List<PdfPageRegion>? RedactRegions { get; set; }
    public List<DuplicateCleanGroup>? CleanGroups { get; set; }
    public List<string>? EmptyDirectories { get; set; }
    public bool AutoZip { get; set; }
    public bool DeleteIntermediateFiles { get; set; }
    public int ImageQuality { get; set; } = 90;
}

public sealed class WorkerResponse
{
    public string Id { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string? Error { get; set; }
    public int PageCount { get; set; }
    public int DeletedDirectoriesCount { get; set; }
    public int PageIndex { get; set; }
    public string? ImageBase64 { get; set; }
    public string? ExtractedText { get; set; }
    public string? OutputFilePath { get; set; }
    public string? OutputDirectory { get; set; }
    public List<string>? OutputFiles { get; set; }
    public List<DuplicateGroupInfo>? DuplicateGroups { get; set; }
    public List<string>? EmptyDirectories { get; set; }
    public List<FileMoveRecord>? MovedFiles { get; set; }

    public static WorkerResponse Ok(
        string id,
        int pageCount = 0,
        int pageIndex = 0,
        string? imageBase64 = null,
        string? extractedText = null,
        string? outputFilePath = null,
        string? outputDirectory = null,
        List<string>? outputFiles = null,
        List<DuplicateGroupInfo>? duplicateGroups = null,
        List<string>? emptyDirectories = null,
        List<FileMoveRecord>? movedFiles = null,
        int deletedDirectoriesCount = 0) =>
        new()
        {
            Id = id,
            Success = true,
            PageCount = pageCount,
            DeletedDirectoriesCount = deletedDirectoriesCount,
            PageIndex = pageIndex,
            ImageBase64 = imageBase64,
            ExtractedText = extractedText,
            OutputFilePath = outputFilePath,
            OutputDirectory = outputDirectory,
            OutputFiles = outputFiles,
            DuplicateGroups = duplicateGroups,
            EmptyDirectories = emptyDirectories,
            MovedFiles = movedFiles
        };

    public static WorkerResponse Fail(
        string id,
        string error,
        List<FileMoveRecord>? movedFiles = null,
        int pageCount = 0) =>
        new()
        {
            Id = id,
            Success = false,
            Error = error,
            MovedFiles = movedFiles,
            PageCount = pageCount
        };
}
