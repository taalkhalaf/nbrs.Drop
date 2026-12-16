using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using nbrs.Drop.App.Native;
using nbrs.Drop.Core.Ipc;

namespace nbrs.Drop.App.Services;

/// <summary>
/// Exception thrown when the Worker reports an operation failure, preserving any partial file moves for Undo.
/// </summary>
public sealed class WorkerOperationException : InvalidOperationException
{
    public IReadOnlyList<FileMoveRecord> MovedFiles { get; }

    public WorkerOperationException(string message, IReadOnlyList<FileMoveRecord>? movedFiles = null)
        : base(message)
    {
        MovedFiles = movedFiles ?? Array.Empty<FileMoveRecord>();
    }
}

/// <summary>
/// Manages the lifecycle and NDJSON IPC communication with the isolated nbrs.Drop.Worker process.
/// </summary>
public sealed class PdfWorkerClient : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SemaphoreSlim _ipcLock = new(1, 1);
    private readonly StringBuilder _stderrBuffer = new();
    private Win32JobObject? _jobObject;
    private Process? _process;
    private bool _disposed;

    public void Start()
    {
        if (_process is { HasExited: false })
        {
            return;
        }

        _stderrBuffer.Clear();
        _jobObject ??= new Win32JobObject();

        var workerPath = ResolveWorkerExecutablePath();
        var startInfo = new ProcessStartInfo
        {
            FileName = workerPath,
            WorkingDirectory = Path.GetDirectoryName(workerPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };

        _process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("تعذر تشغيل عملية المعالجة المنفصلة (nbrs.Drop.Worker).");

        _jobObject.AssignProcess(_process);
        _process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrEmpty(args.Data))
            {
                lock (_stderrBuffer)
                {
                    if (_stderrBuffer.Length < 4096)
                    {
                        _stderrBuffer.AppendLine(args.Data);
                    }
                }
            }
        };
        _process.BeginErrorReadLine();
    }

    public async Task<int> OpenPdfAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "open_pdf",
            FilePath = filePath
        }, cancellationToken);

        return response.PageCount;
    }

    public async Task<byte[]> RenderThumbnailAsync(int pageIndex, int maxWidth = 340, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "render_thumbnail",
            PageIndex = pageIndex,
            MaxWidth = maxWidth
        }, cancellationToken);

        if (string.IsNullOrEmpty(response.ImageBase64))
        {
            throw new InvalidOperationException($"لم تُرجع صورة للمعاينة للصفحة {pageIndex + 1}.");
        }

        return Convert.FromBase64String(response.ImageBase64);
    }

    public async Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)> SplitPdfAsync(
        string filePath,
        string outputDirectory,
        List<SplitPageInstruction> pages,
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "split_pdf",
            FilePath = filePath,
            OutputDirectory = outputDirectory,
            SplitPages = pages,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        return NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
    }

    public async Task<string> MergePdfsAsync(
        List<string> inputFiles,
        string? outputFilePath = null,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "merge_pdfs",
            InputFiles = inputFiles,
            OutputFilePath = outputFilePath
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الملف المدمج.");
    }

    public async Task<string> CreateZipAsync(
        List<string> inputFiles,
        string? outputZipPath = null,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "create_zip",
            InputFiles = inputFiles,
            OutputFilePath = outputZipPath
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ ZIP.");
    }

    public async Task<string> CompressPdfAsync(
        string filePath,
        string level,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "compress_pdf",
            FilePath = filePath,
            CompressionLevel = level
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الملف المضغوط.");
    }

    public async Task<(string OutputDirectory, string? ZipPath, IReadOnlyList<string> OutputFiles)> ExportPdfToImagesAsync(
        string filePath,
        string format,
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "pdf_to_images",
            FilePath = filePath,
            ImageFormat = format,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        var (validZip, validFiles) = NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
        var resolvedDir = (!string.IsNullOrWhiteSpace(response.OutputDirectory) && Directory.Exists(response.OutputDirectory)
                ? response.OutputDirectory
                : Path.GetDirectoryName(validZip))
            ?? throw new InvalidOperationException("لم يُرجع مجلد الصور.");

        return (resolvedDir, validZip, validFiles);
    }

    public async Task<string> OrganizePdfAsync(
        string filePath,
        List<OrganizePageInstruction> pages,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "organize_pdf",
            FilePath = filePath,
            OrganizePages = pages
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الملف المنظم.");
    }

    public async Task<string> FlattenPdfAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "flatten_pdf",
            FilePath = filePath
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الملف المسطح.");
    }

    public async Task<string> GrayscalePdfAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "grayscale_pdf",
            FilePath = filePath
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الملف الرمادي.");
    }

    public async Task<string> SecurityPdfAsync(
        string filePath,
        string action,
        string password,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "security_pdf",
            FilePath = filePath,
            SecurityAction = action,
            Password = password
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الملف الناتج.");
    }

    public async Task<string> WatermarkPdfAsync(
        string filePath,
        WatermarkOptions options,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "watermark_pdf",
            FilePath = filePath,
            Watermark = options
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الملف الموسوم.");
    }

    public async Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)> ConvertImagesAsync(
        List<string> inputFiles,
        string format,
        int imageQuality = 90,
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "convert_images",
            InputFiles = inputFiles,
            ImageFormat = format,
            ImageQuality = imageQuality,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        return NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
    }

    public async Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)> ResizeImagesAsync(
        List<string> inputFiles,
        string mode,
        int customWidth = 0,
        int customHeight = 0,
        int imageQuality = 90,
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "resize_images",
            InputFiles = inputFiles,
            ResizeMode = mode,
            CustomWidth = customWidth,
            CustomHeight = customHeight,
            ImageQuality = imageQuality,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        return NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
    }

    public async Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)> StripExifAsync(
        List<string> inputFiles,
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "strip_exif",
            InputFiles = inputFiles,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        return NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
    }

    public async Task<string> ImagesToPdfAsync(
        List<string> inputFiles,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "images_to_pdf",
            InputFiles = inputFiles
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF.");
    }

    public async Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)> CompressImagesAsync(
        List<string> inputFiles,
        string level = "Medium",
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "compress_images",
            InputFiles = inputFiles,
            CompressionLevel = level,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        return NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
    }

    public async Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)> RotateImagesAsync(
        List<string> inputFiles,
        int rotationDegrees,
        string? flipMode = null,
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "rotate_images",
            InputFiles = inputFiles,
            RotationDegrees = rotationDegrees,
            FlipMode = flipMode,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        return NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
    }

    public async Task<string> CropImageAsync(
        string filePath,
        NormalizedRect cropRect,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "crop_image",
            FilePath = filePath,
            CropRect = cropRect
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الصورة المقصوصة.");
    }

    public async Task<string> BlurImageAsync(
        string filePath,
        List<NormalizedRect> regions,
        string style = "Gaussian",
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "blur_image",
            FilePath = filePath,
            BlurRegions = regions,
            BlurStyle = style
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار الصورة المطموسة.");
    }

    public async Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)> WatermarkImagesAsync(
        List<string> inputFiles,
        ImageWatermarkOptions options,
        bool autoZip = false,
        bool deleteIntermediate = false,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "watermark_images",
            InputFiles = inputFiles,
            ImageWatermark = options,
            AutoZip = autoZip,
            DeleteIntermediateFiles = deleteIntermediate
        }, cancellationToken);

        return NormalizeBatchOutputs(response, autoZip, deleteIntermediate);
    }

    public async Task<string> RotatePdfAsync(
        string filePath,
        int rotationDegrees,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "rotate_pdf",
            FilePath = filePath,
            RotationDegrees = rotationDegrees
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF المدوّر.");
    }

    public async Task<string> RepairPdfAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "repair_pdf",
            FilePath = filePath
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF المُصلح.");
    }

    public async Task<string> SignPdfAsync(
        string filePath,
        PdfSignaturePlacement placement,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "sign_pdf",
            FilePath = filePath,
            SignaturePlacement = placement
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF الموقّع.");
    }

    public async Task<string> CropPdfAsync(
        string filePath,
        NormalizedRect cropRect,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "crop_pdf",
            FilePath = filePath,
            CropRect = cropRect
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF المقصوص.");
    }

    public async Task<string> RedactPdfAsync(
        string filePath,
        List<PdfPageRegion> regions,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "redact_pdf",
            FilePath = filePath,
            RedactRegions = regions
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF المنقّح.");
    }

    public async Task<byte[]> ComparePdfsPageAsync(
        string pdfPathA,
        string pdfPathB,
        int pageIndex,
        int maxWidth = 800,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "compare_pdfs",
            InputFiles = new List<string> { pdfPathA, pdfPathB },
            PageIndex = pageIndex,
            MaxWidth = maxWidth
        }, cancellationToken);

        if (string.IsNullOrEmpty(response.ImageBase64))
        {
            throw new InvalidOperationException("لم تُرجع صورة المقارنة.");
        }

        return Convert.FromBase64String(response.ImageBase64);
    }

    public async Task<string> OcrImageAsync(
        string filePath,
        string language = "ara+eng",
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "ocr_image",
            FilePath = filePath,
            OcrLanguage = language
        }, cancellationToken);

        return response.ExtractedText ?? string.Empty;
    }

    public async Task<string> OcrPdfAsync(
        string filePath,
        string language = "ara+eng",
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "ocr_pdf",
            FilePath = filePath,
            OcrLanguage = language
        }, cancellationToken);

        return response.ExtractedText ?? string.Empty;
    }

    public async Task<byte[]> PreviewScanAsync(
        ScanPageSpec spec,
        int maxWidth = 850,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "preview_scan",
            ScanPage = spec,
            MaxWidth = maxWidth
        }, cancellationToken);

        if (string.IsNullOrEmpty(response.ImageBase64))
        {
            throw new InvalidOperationException("لم تُرجع معاينة المستند.");
        }

        return Convert.FromBase64String(response.ImageBase64);
    }

    public async Task<string> ExportScanToPdfAsync(
        List<ScanPageSpec> pages,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "export_scan_pdf",
            ScanPages = pages
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF الممسوح.");
    }

    public async Task<string> ZipFolderAsync(
        string folderPath,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "zip_folder",
            FilePath = folderPath,
            Password = password
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ ZIP.");
    }

    public async Task<List<FileMoveRecord>> SortFolderAsync(
        string folderPath,
        string sortMode,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "sort_folder",
            FilePath = folderPath,
            SortMode = sortMode
        }, cancellationToken);

        return response.MovedFiles ?? new List<FileMoveRecord>();
    }

    public async Task<string> MergeFolderToPdfAsync(
        string folderPath,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "merge_folder_pdf",
            FilePath = folderPath
        }, cancellationToken);

        return response.OutputFilePath ?? throw new InvalidOperationException("لم يُرجع مسار ملف الـ PDF.");
    }

    public async Task<List<FileMoveRecord>> FlattenFolderAsync(
        string folderPath,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "flatten_folder",
            FilePath = folderPath
        }, cancellationToken);

        return response.MovedFiles ?? new List<FileMoveRecord>();
    }

    public async Task<(List<DuplicateGroupInfo> Groups, List<string> EmptyDirectories)> ScanDuplicatesAsync(
        string folderPath,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "scan_duplicates",
            FilePath = folderPath
        }, cancellationToken);

        return (
            response.DuplicateGroups ?? new List<DuplicateGroupInfo>(),
            response.EmptyDirectories ?? new List<string>());
    }

    public async Task<(int RecycledFiles, int DeletedDirectories)> CleanDuplicatesAsync(
        List<DuplicateCleanGroup> cleanGroups,
        List<string> emptyDirectories,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "clean_duplicates",
            CleanGroups = cleanGroups,
            EmptyDirectories = emptyDirectories
        }, cancellationToken);

        return (response.PageCount, response.DeletedDirectoriesCount);
    }

    private static (string? ZipPath, IReadOnlyList<string> OutputFiles) NormalizeBatchOutputs(
        WorkerResponse response,
        bool autoZip,
        bool deleteIntermediate)
    {
        var validZip = !string.IsNullOrWhiteSpace(response.OutputFilePath) && File.Exists(response.OutputFilePath)
            ? response.OutputFilePath
            : null;

        if (autoZip && deleteIntermediate)
        {
            return (validZip, validZip is not null ? new[] { validZip } : Array.Empty<string>());
        }

        var existingFiles = (response.OutputFiles ?? Enumerable.Empty<string>())
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .ToList();

        return (validZip, existingFiles);
    }

    private async Task<WorkerResponse> SendAsync(WorkerRequest request, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ipcLock.WaitAsync(cancellationToken);
        try
        {
            if (_process is null || _process.HasExited)
            {
                Start();
            }

            var general = SettingsService.Current.General;
            if (string.IsNullOrWhiteSpace(request.CustomOutputDirectory) &&
                general.UseCustomOutputFolder &&
                Directory.Exists(general.CustomOutputFolder))
            {
                request.CustomOutputDirectory = general.CustomOutputFolder;
            }

            var json = JsonSerializer.Serialize(request, JsonOptions);
            await _process!.StandardInput.WriteLineAsync(json.AsMemory(), cancellationToken);
            await _process.StandardInput.FlushAsync(cancellationToken);

            string? line;
            try
            {
                line = await _process.StandardOutput.ReadLineAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Reset worker so a cancelled in-flight response never desynchronizes future requests
                KillProcessQuietly();
                throw;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                string err;
                lock (_stderrBuffer)
                {
                    err = _stderrBuffer.ToString().Trim();
                }

                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(err) ? "انقطع الاتصال مع عملية المعالجة." : err);
            }

            var response = JsonSerializer.Deserialize<WorkerResponse>(line, JsonOptions)
                ?? throw new InvalidOperationException("استجابة غير صالحة من عملية المعالجة.");

            if (!string.Equals(response.Id, request.Id, StringComparison.Ordinal))
            {
                KillProcessQuietly();
                throw new InvalidOperationException("اختل تسلسل الاستجابة مع عملية المعالجة، يرجى إعادة المحاولة.");
            }

            if (!response.Success)
            {
                throw new WorkerOperationException(response.Error ?? "فشل تنفيذ العملية.", response.MovedFiles);
            }

            return response;
        }
        finally
        {
            _ipcLock.Release();
        }
    }

    private static string ResolveWorkerExecutablePath()
    {
        var localExe = Path.Combine(AppContext.BaseDirectory, "nbrs.Drop.Worker.exe");
        if (File.Exists(localExe))
        {
            return localExe;
        }

        // Dev layout: src/nbrs.Drop.App/bin/<Config>/net8.0-windows -> src/nbrs.Drop.Worker/bin/<Config>/net8.0
        var baseDir = new DirectoryInfo(AppContext.BaseDirectory);
        var configDir = baseDir.Parent; // Debug or Release
        var srcDir = configDir?.Parent?.Parent?.Parent; // src
        if (srcDir is not null && configDir is not null)
        {
            var devExe = Path.Combine(srcDir.FullName, "nbrs.Drop.Worker", "bin", configDir.Name, "net8.0", "nbrs.Drop.Worker.exe");
            if (File.Exists(devExe))
            {
                return devExe;
            }
        }

        throw new FileNotFoundException("تعذر العثور على nbrs.Drop.Worker.exe.");
    }

    private void KillProcessQuietly()
    {
        if (_process is null) return;
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore
        }
        finally
        {
            _process.Dispose();
            _process = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var lockAcquired = false;

        try
        {
            lockAcquired = await _ipcLock.WaitAsync(400);
            if (_process is not null)
            {
                if (!lockAcquired)
                {
                    KillProcessQuietly();
                }
                else if (!_process.HasExited)
                {
                    var shutdownJson = JsonSerializer.Serialize(
                        new WorkerRequest { Id = "shutdown", Command = "shutdown" },
                        JsonOptions);

                    await _process.StandardInput.WriteLineAsync(shutdownJson);
                    await _process.StandardInput.FlushAsync();
                    _process.StandardInput.Close();

                    using var cts = new CancellationTokenSource(800);
                    try
                    {
                        await _process.WaitForExitAsync(cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        KillProcessQuietly();
                    }
                }
            }
        }
        catch
        {
            KillProcessQuietly();
        }
        finally
        {
            _process?.Dispose();
            _process = null;
            _jobObject?.Dispose();
            _jobObject = null;
            if (lockAcquired)
            {
                _ipcLock.Release();
            }
            _ipcLock.Dispose();
        }
    }
}
