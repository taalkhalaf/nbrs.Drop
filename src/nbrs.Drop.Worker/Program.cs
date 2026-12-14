using System.Text;
using System.Text.Json;
using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.FileSystem;
using nbrs.Drop.Engines.Pdf;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;

var jsonOptions = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
};

using var thumbnailEngine = new PdfThumbnailEngine();
string? activePdfPath = null;

while (await Console.In.ReadLineAsync() is { } line)
{
    line = line.TrimStart('\uFEFF');
    if (string.IsNullOrWhiteSpace(line))
    {
        continue;
    }

    WorkerResponse response;
    var shouldExit = false;

    try
    {
        var request = JsonSerializer.Deserialize<WorkerRequest>(line, jsonOptions);
        if (request is null)
        {
            continue;
        }

        switch (request.Command)
        {
            case "open_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath) || !File.Exists(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "ملف الـ PDF غير موجود.");
                    break;
                }

                activePdfPath = request.FilePath;
                var pageCount = thumbnailEngine.OpenDocument(activePdfPath);
                response = WorkerResponse.Ok(request.Id, pageCount: pageCount);
                break;

            case "render_thumbnail":
                var bmpBytes = thumbnailEngine.RenderPageThumbnailBmp(request.PageIndex, request.MaxWidth);
                var base64 = Convert.ToBase64String(bmpBytes);
                response = WorkerResponse.Ok(
                    request.Id,
                    pageIndex: request.PageIndex,
                    imageBase64: base64);
                break;

            case "split_pdf":
                var sourcePath = !string.IsNullOrWhiteSpace(request.FilePath) ? request.FilePath : activePdfPath;
                if (string.IsNullOrWhiteSpace(sourcePath) ||
                    string.IsNullOrWhiteSpace(request.OutputDirectory) ||
                    request.SplitPages is null ||
                    request.SplitPages.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "بيانات التقسيم غير مكتملة.");
                    break;
                }

                var outputFiles = PdfSplitEngine.SplitPages(
                    sourcePath,
                    request.OutputDirectory,
                    request.SplitPages);

                response = WorkerResponse.Ok(request.Id, outputFiles: outputFiles);
                break;

            case "merge_pdfs":
                if (request.InputFiles is null || request.InputFiles.Count < 2)
                {
                    response = WorkerResponse.Fail(request.Id, "يجب اختيار ملفي PDF على الأقل للدمج.");
                    break;
                }

                var mergedPath = PdfMergeEngine.Merge(request.InputFiles, request.OutputFilePath);
                response = WorkerResponse.Ok(request.Id, outputFilePath: mergedPath);
                break;

            case "create_zip":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "لا توجد ملفات لضغطها.");
                    break;
                }

                var zipPath = ZipArchiveEngine.CreateZip(request.InputFiles, request.OutputFilePath);
                response = WorkerResponse.Ok(request.Id, outputFilePath: zipPath);
                break;

            case "shutdown":
                response = WorkerResponse.Ok(request.Id);
                shouldExit = true;
                break;

            default:
                response = WorkerResponse.Fail(request.Id, $"أمر غير معروف: {request.Command}");
                break;
        }
    }
    catch (Exception ex)
    {
        response = WorkerResponse.Fail(string.Empty, ex.Message);
    }

    var json = JsonSerializer.Serialize(response, jsonOptions);
    await Console.Out.WriteLineAsync(json);
    await Console.Out.FlushAsync();

    if (shouldExit)
    {
        break;
    }
}
