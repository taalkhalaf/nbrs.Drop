namespace nbrs.Drop.Core.Ipc;

public sealed record SplitPageInstruction(int PageNumber, string DesiredName);

public sealed class WorkerRequest
{
    public string Id { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public string? FilePath { get; set; }
    public List<string>? InputFiles { get; set; }
    public int PageIndex { get; set; }
    public int MaxWidth { get; set; } = 340;
    public string? OutputDirectory { get; set; }
    public string? OutputFilePath { get; set; }
    public List<SplitPageInstruction>? SplitPages { get; set; }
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
    public List<string>? OutputFiles { get; set; }

    public static WorkerResponse Ok(
        string id,
        int pageCount = 0,
        int pageIndex = 0,
        string? imageBase64 = null,
        string? outputFilePath = null,
        List<string>? outputFiles = null) =>
        new()
        {
            Id = id,
            Success = true,
            PageCount = pageCount,
            PageIndex = pageIndex,
            ImageBase64 = imageBase64,
            OutputFilePath = outputFilePath,
            OutputFiles = outputFiles
        };

    public static WorkerResponse Fail(string id, string error) =>
        new()
        {
            Id = id,
            Success = false,
            Error = error
        };
}
