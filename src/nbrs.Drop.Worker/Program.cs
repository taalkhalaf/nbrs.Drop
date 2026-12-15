using System.Text;
using System.Text.Json;
using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Engines.FileSystem;
using nbrs.Drop.Engines.Imaging;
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
                var thumbBytes = thumbnailEngine.RenderPageThumbnailJpeg(request.PageIndex, request.MaxWidth);
                var base64 = Convert.ToBase64String(thumbBytes);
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

                var splitZip = ApplyPostActionAutoZip(request, outputFiles, request.OutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: splitZip, outputDirectory: request.OutputDirectory, outputFiles: outputFiles);
                break;

            case "merge_pdfs":
                if (request.InputFiles is null || request.InputFiles.Count < 2)
                {
                    response = WorkerResponse.Fail(request.Id, "يجب اختيار ملفي PDF على الأقل للدمج.");
                    break;
                }

                var mergedPath = PdfMergeEngine.Merge(request.InputFiles, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: mergedPath);
                break;

            case "create_zip":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "لا توجد ملفات لضغطها.");
                    break;
                }

                var zipPath = ZipArchiveEngine.CreateZip(request.InputFiles, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: zipPath);
                break;

            case "compress_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var compressedPath = PdfCompressEngine.Compress(
                    request.FilePath,
                    request.CompressionLevel ?? "Medium",
                    request.OutputFilePath,
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: compressedPath);
                break;

            case "pdf_to_images":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var (imgDir, imgFiles) = PdfToImagesEngine.Export(
                    request.FilePath,
                    request.ImageFormat ?? "jpg",
                    1650,
                    request.CustomOutputDirectory);
                var imgZip = ApplyPostActionAutoZip(request, imgFiles, imgDir);
                response = WorkerResponse.Ok(request.Id, outputFilePath: imgZip, outputDirectory: imgDir, outputFiles: imgFiles);
                break;

            case "organize_pdf":
                var orgSource = !string.IsNullOrWhiteSpace(request.FilePath) ? request.FilePath : activePdfPath;
                if (string.IsNullOrWhiteSpace(orgSource) || request.OrganizePages is null)
                {
                    response = WorkerResponse.Fail(request.Id, "بيانات تنظيم الصفحات غير مكتملة.");
                    break;
                }

                var organizedPath = PdfOrganizeEngine.Organize(orgSource, request.OrganizePages, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: organizedPath);
                break;

            case "flatten_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var flattenedPath = PdfTransformEngine.Flatten(request.FilePath, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: flattenedPath);
                break;

            case "grayscale_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var grayPath = PdfTransformEngine.ConvertToGrayscale(request.FilePath, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: grayPath);
                break;

            case "security_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var secPath = string.Equals(request.SecurityAction, "unlock", StringComparison.OrdinalIgnoreCase)
                    ? PdfTransformEngine.Unlock(request.FilePath, request.Password ?? string.Empty, request.OutputFilePath, request.CustomOutputDirectory)
                    : PdfTransformEngine.Protect(request.FilePath, request.Password ?? string.Empty, request.OwnerPassword, request.OutputFilePath, request.CustomOutputDirectory);

                response = WorkerResponse.Ok(request.Id, outputFilePath: secPath);
                break;

            case "watermark_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath) || request.Watermark is null)
                {
                    response = WorkerResponse.Fail(request.Id, "بيانات العلامة المائية غير مكتملة.");
                    break;
                }

                var wmPath = PdfWatermarkEngine.Apply(request.FilePath, request.Watermark, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: wmPath);
                break;

            case "convert_images":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "لا توجد صور للتحويل.");
                    break;
                }

                var converted = ImageToolsEngine.ConvertFormat(
                    request.InputFiles,
                    request.ImageFormat ?? "jpg",
                    request.ImageQuality > 0 ? request.ImageQuality : 90,
                    request.CustomOutputDirectory);
                var convZip = ApplyPostActionAutoZip(request, converted);
                response = WorkerResponse.Ok(request.Id, outputFilePath: convZip, outputFiles: converted);
                break;

            case "resize_images":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "لا توجد صور لتغيير أبعادها.");
                    break;
                }

                var resized = ImageToolsEngine.Resize(
                    request.InputFiles,
                    request.ResizeMode ?? "50%",
                    request.CustomWidth,
                    request.CustomHeight,
                    request.ImageQuality > 0 ? request.ImageQuality : 90,
                    request.CustomOutputDirectory);
                var resizeZip = ApplyPostActionAutoZip(request, resized);
                response = WorkerResponse.Ok(request.Id, outputFilePath: resizeZip, outputFiles: resized);
                break;

            case "strip_exif":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "لا توجد صور لمسح بياناتها.");
                    break;
                }

                var stripped = ImageToolsEngine.StripExif(request.InputFiles, request.CustomOutputDirectory);
                var stripZip = ApplyPostActionAutoZip(request, stripped);
                response = WorkerResponse.Ok(request.Id, outputFilePath: stripZip, outputFiles: stripped);
                break;

            case "images_to_pdf":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "لا توجد صور للدمج.");
                    break;
                }

                var imgPdfPath = ImageToolsEngine.ImagesToPdf(request.InputFiles, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: imgPdfPath);
                break;

            case "preview_scan":
                if (request.ScanPage is null)
                {
                    response = WorkerResponse.Fail(request.Id, "بيانات معاينة المسح غير مكتملة.");
                    break;
                }

                var previewJpg = DocumentScanEngine.PreviewScanJpeg(request.ScanPage, request.MaxWidth);
                response = WorkerResponse.Ok(request.Id, imageBase64: Convert.ToBase64String(previewJpg));
                break;

            case "export_scan_pdf":
                if (request.ScanPages is null || request.ScanPages.Count == 0)
                {
                    response = WorkerResponse.Fail(request.Id, "لا توجد صفحات للتصدير.");
                    break;
                }

                var scanPdfPath = DocumentScanEngine.ExportToA4Pdf(request.ScanPages, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: scanPdfPath);
                break;

            case "zip_folder":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار المجلد غير محدد.");
                    break;
                }

                var folderZipPath = FolderToolsEngine.ZipFolder(request.FilePath, request.Password, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: folderZipPath);
                break;

            case "sort_folder":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار المجلد غير محدد.");
                    break;
                }

                var sortMoves = FolderToolsEngine.SortFolder(request.FilePath, request.SortMode ?? "Type");
                response = WorkerResponse.Ok(request.Id, pageCount: sortMoves.Count, movedFiles: sortMoves);
                break;

            case "merge_folder_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار المجلد غير محدد.");
                    break;
                }

                var folderPdfPath = FolderToolsEngine.MergeFolderToPdf(request.FilePath, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(request.Id, outputFilePath: folderPdfPath);
                break;

            case "flatten_folder":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار المجلد غير محدد.");
                    break;
                }

                var flattenMoves = FolderToolsEngine.FlattenFolder(request.FilePath);
                response = WorkerResponse.Ok(request.Id, pageCount: flattenMoves.Count, movedFiles: flattenMoves);
                break;

            case "scan_duplicates":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(request.Id, "مسار المجلد غير محدد.");
                    break;
                }

                var (groups, emptyDirs) = FolderToolsEngine.ScanDuplicatesAndEmpty(request.FilePath);
                response = WorkerResponse.Ok(request.Id, duplicateGroups: groups, emptyDirectories: emptyDirs);
                break;

            case "clean_duplicates":
                var recycledCount = FolderToolsEngine.CleanDuplicatesAndEmpty(
                    request.InputFiles ?? new List<string>(),
                    request.EmptyDirectories ?? new List<string>());
                response = WorkerResponse.Ok(request.Id, pageCount: recycledCount);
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

thumbnailEngine.Dispose();
PdfThumbnailEngine.DestroyLibrary();

static string? ApplyPostActionAutoZip(WorkerRequest request, IReadOnlyList<string> outputFiles, string? createdSubDir = null)
{
    if (!request.AutoZip || outputFiles.Count == 0)
    {
        return null;
    }

    string? desiredZipPath = null;
    if (!string.IsNullOrWhiteSpace(createdSubDir))
    {
        var trimmed = createdSubDir.TrimEnd('\\', '/');
        var parent = Path.GetDirectoryName(trimmed);
        var name = Path.GetFileName(trimmed);
        if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
        {
            desiredZipPath = ResolveUniqueZipPath(parent, name);
        }
    }
    else
    {
        var first = outputFiles[0];
        var parent = Path.GetDirectoryName(first);
        var name = Path.GetFileNameWithoutExtension(first);
        if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
        {
            desiredZipPath = ResolveUniqueZipPath(parent, $"{name}_مضغوط");
        }
    }

    var zipPath = ZipArchiveEngine.CreateZip(outputFiles, desiredZipPath);

    if (request.DeleteIntermediateFiles)
    {
        foreach (var f in outputFiles)
        {
            try
            {
                if (File.Exists(f)) File.Delete(f);
            }
            catch
            {
                // Ignore cleanup error
            }
        }

        if (!string.IsNullOrWhiteSpace(createdSubDir) && Directory.Exists(createdSubDir))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(createdSubDir).Any())
                {
                    Directory.Delete(createdSubDir, recursive: false);
                }
            }
            catch
            {
                // Ignore cleanup error
            }
        }
    }

    return zipPath;
}

static string ResolveUniqueZipPath(string directory, string baseName)
{
    var candidate = Path.Combine(directory, $"{baseName}.zip");
    var counter = 2;
    while (File.Exists(candidate))
    {
        candidate = Path.Combine(directory, $"{baseName} ({counter}).zip");
        counter++;
    }
    return candidate;
}
