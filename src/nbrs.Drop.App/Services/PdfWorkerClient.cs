using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using nbrs.Drop.Core.Ipc;

namespace nbrs.Drop.App.Services;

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
    private Process? _process;
    private bool _disposed;

    public void Start()
    {
        if (_process is { HasExited: false })
        {
            return;
        }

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

    public async Task<IReadOnlyList<string>> SplitPdfAsync(
        string filePath,
        string outputDirectory,
        List<SplitPageInstruction> pages,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Command = "split_pdf",
            FilePath = filePath,
            OutputDirectory = outputDirectory,
            SplitPages = pages
        }, cancellationToken);

        return response.OutputFiles ?? new List<string>();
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

            var json = JsonSerializer.Serialize(request, JsonOptions);
            await _process!.StandardInput.WriteLineAsync(json.AsMemory(), cancellationToken);
            await _process.StandardInput.FlushAsync(cancellationToken);

            var line = await _process.StandardOutput.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(line))
            {
                var err = await _process.StandardError.ReadToEndAsync(cancellationToken);
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(err) ? "انقطع الاتصال مع عملية المعالجة." : err);
            }

            var response = JsonSerializer.Deserialize<WorkerResponse>(line, JsonOptions)
                ?? throw new InvalidOperationException("استجابة غير صالحة من عملية المعالجة.");

            if (!response.Success)
            {
                throw new InvalidOperationException(response.Error ?? "فشل تنفيذ العملية.");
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

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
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
                        _process.Kill(entireProcessTree: true);
                    }
                }
            }
            catch
            {
                try
                {
                    if (!_process.HasExited)
                    {
                        _process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Ignore cleanup errors on exit
                }
            }
            finally
            {
                _process.Dispose();
                _process = null;
            }
        }

        _ipcLock.Dispose();
    }
}
