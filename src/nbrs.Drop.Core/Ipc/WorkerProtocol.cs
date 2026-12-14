namespace nbrs.Drop.Core.Ipc;

public sealed record SplitPageInstruction(int PageNumber, string DesiredName);

public sealed record OrganizePageInstruction(int PageNumber, int RotationDegrees);

public sealed record ScanPoint(double X, double Y);

public sealed record ScanPageSpec(
    string ImagePath,
    List<ScanPoint> Corners,
    string Filter,
    int RotationDegrees);

public sealed record DuplicateFileEntry(string FullPath, long SizeBytes);

public sealed record DuplicateGroupInfo(string Sha256Hash, long SizeBytes, List<string> FilePaths);

public sealed record FileMoveRecord(string SourcePath, string TargetPath);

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
    public int PageIndex { get; set; }
    public string? ImageBase64 { get; set; }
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
        string? outputFilePath = null,
        string? outputDirectory = null,
        List<string>? outputFiles = null,
        List<DuplicateGroupInfo>? duplicateGroups = null,
        List<string>? emptyDirectories = null,
        List<FileMoveRecord>? movedFiles = null) =>
        new()
        {
            Id = id,
            Success = true,
            PageCount = pageCount,
            PageIndex = pageIndex,
            ImageBase64 = imageBase64,
            OutputFilePath = outputFilePath,
            OutputDirectory = outputDirectory,
            OutputFiles = outputFiles,
            DuplicateGroups = duplicateGroups,
            EmptyDirectories = emptyDirectories,
            MovedFiles = movedFiles
        };

    public static WorkerResponse Fail(string id, string error) =>
        new()
        {
            Id = id,
            Success = false,
            Error = error
        };
}
