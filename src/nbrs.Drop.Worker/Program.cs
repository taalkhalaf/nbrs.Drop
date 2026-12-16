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
    var requestId = TryExtractRequestId(line);

    try
    {
        var request = JsonSerializer.Deserialize<WorkerRequest>(line, jsonOptions);
        if (request is null)
        {
            continue;
        }

        requestId = request.Id ?? string.Empty;

        switch (request.Command)
        {
            case "open_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath) || !File.Exists(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "ملف الـ PDF غير موجود.");
                    break;
                }

                activePdfPath = request.FilePath;
                var pageCount = thumbnailEngine.OpenDocument(activePdfPath);
                response = WorkerResponse.Ok(requestId, pageCount: pageCount);
                break;

            case "render_thumbnail":
                var thumbBytes = thumbnailEngine.RenderPageThumbnailJpeg(request.PageIndex, request.MaxWidth);
                var base64 = Convert.ToBase64String(thumbBytes);
                response = WorkerResponse.Ok(
                    requestId,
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
                    response = WorkerResponse.Fail(requestId, "بيانات التقسيم غير مكتملة.");
                    break;
                }

                var outputFiles = PdfSplitEngine.SplitPages(
                    sourcePath,
                    request.OutputDirectory,
                    request.SplitPages);

                var (splitZip, splitFinalFiles, splitFinalDir) = FinalizeBatchOutput(
                    request,
                    outputFiles,
                    request.OutputDirectory);
                response = WorkerResponse.Ok(
                    requestId,
                    outputFilePath: splitZip,
                    outputDirectory: splitFinalDir,
                    outputFiles: splitFinalFiles);
                break;

            case "merge_pdfs":
                if (request.InputFiles is null || request.InputFiles.Count < 2)
                {
                    response = WorkerResponse.Fail(requestId, "يجب اختيار ملفي PDF على الأقل للدمج.");
                    break;
                }

                var mergedPath = PdfMergeEngine.Merge(request.InputFiles, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: mergedPath);
                break;

            case "create_zip":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد ملفات لضغطها.");
                    break;
                }

                var zipPath = ZipArchiveEngine.CreateZip(request.InputFiles, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: zipPath);
                break;

            case "compress_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var compressedPath = PdfCompressEngine.Compress(
                    request.FilePath,
                    request.CompressionLevel ?? "Medium",
                    request.OutputFilePath,
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: compressedPath);
                break;

            case "pdf_to_images":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var (imgDir, imgFiles) = PdfToImagesEngine.Export(
                    request.FilePath,
                    request.ImageFormat ?? "jpg",
                    1650,
                    request.CustomOutputDirectory);
                var (imgZip, imgFinalFiles, imgFinalDir) = FinalizeBatchOutput(request, imgFiles, imgDir);
                response = WorkerResponse.Ok(
                    requestId,
                    outputFilePath: imgZip,
                    outputDirectory: imgFinalDir,
                    outputFiles: imgFinalFiles);
                break;

            case "organize_pdf":
                var orgSource = !string.IsNullOrWhiteSpace(request.FilePath) ? request.FilePath : activePdfPath;
                if (string.IsNullOrWhiteSpace(orgSource) || request.OrganizePages is null)
                {
                    response = WorkerResponse.Fail(requestId, "بيانات تنظيم الصفحات غير مكتملة.");
                    break;
                }

                var organizedPath = PdfOrganizeEngine.Organize(orgSource, request.OrganizePages, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: organizedPath);
                break;

            case "flatten_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var flattenedPath = PdfTransformEngine.Flatten(request.FilePath, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: flattenedPath);
                break;

            case "grayscale_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var grayPath = PdfTransformEngine.ConvertToGrayscale(request.FilePath, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: grayPath);
                break;

            case "security_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var secPath = string.Equals(request.SecurityAction, "unlock", StringComparison.OrdinalIgnoreCase)
                    ? PdfTransformEngine.Unlock(request.FilePath, request.Password ?? string.Empty, request.OutputFilePath, request.CustomOutputDirectory)
                    : PdfTransformEngine.Protect(request.FilePath, request.Password ?? string.Empty, request.OwnerPassword, request.OutputFilePath, request.CustomOutputDirectory);

                response = WorkerResponse.Ok(requestId, outputFilePath: secPath);
                break;

            case "watermark_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath) || request.Watermark is null)
                {
                    response = WorkerResponse.Fail(requestId, "بيانات العلامة المائية غير مكتملة.");
                    break;
                }

                var wmPath = PdfWatermarkEngine.Apply(request.FilePath, request.Watermark, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: wmPath);
                break;

            case "convert_images":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد صور للتحويل.");
                    break;
                }

                var converted = ImageToolsEngine.ConvertFormat(
                    request.InputFiles,
                    request.ImageFormat ?? "jpg",
                    request.ImageQuality > 0 ? request.ImageQuality : 90,
                    request.CustomOutputDirectory);
                var (convZip, convFinalFiles, _) = FinalizeBatchOutput(request, converted);
                response = WorkerResponse.Ok(requestId, outputFilePath: convZip, outputFiles: convFinalFiles);
                break;

            case "resize_images":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد صور لتغيير أبعادها.");
                    break;
                }

                var resized = ImageToolsEngine.Resize(
                    request.InputFiles,
                    request.ResizeMode ?? "50%",
                    request.CustomWidth,
                    request.CustomHeight,
                    request.ImageQuality > 0 ? request.ImageQuality : 90,
                    request.CustomOutputDirectory);
                var (resizeZip, resizeFinalFiles, _) = FinalizeBatchOutput(request, resized);
                response = WorkerResponse.Ok(requestId, outputFilePath: resizeZip, outputFiles: resizeFinalFiles);
                break;

            case "strip_exif":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد صور لمسح بياناتها.");
                    break;
                }

                var stripped = ImageToolsEngine.StripExif(request.InputFiles, request.CustomOutputDirectory);
                var (stripZip, stripFinalFiles, _) = FinalizeBatchOutput(request, stripped);
                response = WorkerResponse.Ok(requestId, outputFilePath: stripZip, outputFiles: stripFinalFiles);
                break;

            case "images_to_pdf":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد صور للدمج.");
                    break;
                }

                var imgPdfPath = ImageToolsEngine.ImagesToPdf(request.InputFiles, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: imgPdfPath);
                break;

            case "compress_images":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد صور للضغط.");
                    break;
                }

                var compImages = ImageToolsEngine.Compress(
                    request.InputFiles,
                    request.CompressionLevel ?? "Medium",
                    request.CustomOutputDirectory);
                var (compImgZip, compImgFinal, _) = FinalizeBatchOutput(request, compImages);
                response = WorkerResponse.Ok(requestId, outputFilePath: compImgZip, outputFiles: compImgFinal);
                break;

            case "rotate_images":
                if (request.InputFiles is null || request.InputFiles.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد صور للتدوير.");
                    break;
                }

                var rotImages = ImageToolsEngine.RotateOrFlip(
                    request.InputFiles,
                    request.RotationDegrees,
                    request.FlipMode,
                    request.CustomOutputDirectory);
                var (rotImgZip, rotImgFinal, _) = FinalizeBatchOutput(request, rotImages);
                response = WorkerResponse.Ok(requestId, outputFilePath: rotImgZip, outputFiles: rotImgFinal);
                break;

            case "crop_image":
                if (string.IsNullOrWhiteSpace(request.FilePath) || request.CropRect is null)
                {
                    response = WorkerResponse.Fail(requestId, "بيانات قص الصورة غير مكتملة.");
                    break;
                }

                var croppedImgPath = ImageToolsEngine.Crop(request.FilePath, request.CropRect, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: croppedImgPath);
                break;

            case "blur_image":
                if (string.IsNullOrWhiteSpace(request.FilePath) || request.BlurRegions is null || request.BlurRegions.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "يرجى تحديد منطقة واحدة على الأقل للطمس.");
                    break;
                }

                var blurredImgPath = ImageToolsEngine.BlurRegions(
                    request.FilePath,
                    request.BlurRegions,
                    request.BlurStyle ?? "Gaussian",
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: blurredImgPath);
                break;

            case "watermark_images":
                if (request.InputFiles is null || request.InputFiles.Count == 0 || request.ImageWatermark is null)
                {
                    response = WorkerResponse.Fail(requestId, "بيانات العلامة المائية غير مكتملة.");
                    break;
                }

                var wmImages = ImageToolsEngine.ApplyWatermark(
                    request.InputFiles,
                    request.ImageWatermark,
                    request.CustomOutputDirectory);
                var (wmImgZip, wmImgFinal, _) = FinalizeBatchOutput(request, wmImages);
                response = WorkerResponse.Ok(requestId, outputFilePath: wmImgZip, outputFiles: wmImgFinal);
                break;

            case "rotate_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var rotPdfPath = PdfTransformEngine.RotateAll(
                    request.FilePath,
                    request.RotationDegrees,
                    request.OutputFilePath,
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: rotPdfPath);
                break;

            case "repair_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var repPdfPath = PdfTransformEngine.Repair(
                    request.FilePath,
                    request.OutputFilePath,
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: repPdfPath);
                break;

            case "sign_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath) || request.SignaturePlacement is null)
                {
                    response = WorkerResponse.Fail(requestId, "بيانات توقيع الـ PDF غير مكتملة.");
                    break;
                }

                var signedPdfPath = PdfTransformEngine.SignPage(
                    request.FilePath,
                    request.SignaturePlacement,
                    request.OutputFilePath,
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: signedPdfPath);
                break;

            case "crop_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath) || request.CropRect is null)
                {
                    response = WorkerResponse.Fail(requestId, "بيانات قص هوامش الـ PDF غير مكتملة.");
                    break;
                }

                var croppedPdfPath = PdfTransformEngine.CropMargins(
                    request.FilePath,
                    request.CropRect,
                    request.OutputFilePath,
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: croppedPdfPath);
                break;

            case "redact_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath) || request.RedactRegions is null || request.RedactRegions.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "يرجى تحديد منطقة واحدة على الأقل للتنقيح.");
                    break;
                }

                var redactedPdfPath = PdfTransformEngine.RedactRegions(
                    request.FilePath,
                    request.RedactRegions,
                    request.OutputFilePath,
                    request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: redactedPdfPath);
                break;

            case "compare_pdfs":
                if (request.InputFiles is null || request.InputFiles.Count < 2)
                {
                    response = WorkerResponse.Fail(requestId, "يرجى تحديد ملفي PDF للمقارنة.");
                    break;
                }

                var diffJpg = PdfTransformEngine.ComparePagesVisual(
                    request.InputFiles[0],
                    request.InputFiles[1],
                    request.PageIndex,
                    request.MaxWidth > 0 ? request.MaxWidth : 800);
                response = WorkerResponse.Ok(requestId, pageIndex: request.PageIndex, imageBase64: Convert.ToBase64String(diffJpg));
                break;

            case "ocr_image":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار الصورة غير محدد.");
                    break;
                }

                var imgOcrText = OcrEngineService.RecognizeImageFile(request.FilePath, request.OcrLanguage ?? "ara+eng");
                response = WorkerResponse.Ok(requestId, extractedText: imgOcrText);
                break;

            case "ocr_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار ملف الـ PDF غير محدد.");
                    break;
                }

                var pdfOcrText = OcrEngineService.RecognizePdfFile(request.FilePath, request.OcrLanguage ?? "ara+eng");
                response = WorkerResponse.Ok(requestId, extractedText: pdfOcrText);
                break;

            case "preview_scan":
                if (request.ScanPage is null)
                {
                    response = WorkerResponse.Fail(requestId, "بيانات معاينة المسح غير مكتملة.");
                    break;
                }

                var previewJpg = DocumentScanEngine.PreviewScanJpeg(request.ScanPage, request.MaxWidth);
                response = WorkerResponse.Ok(requestId, imageBase64: Convert.ToBase64String(previewJpg));
                break;

            case "export_scan_pdf":
                if (request.ScanPages is null || request.ScanPages.Count == 0)
                {
                    response = WorkerResponse.Fail(requestId, "لا توجد صفحات للتصدير.");
                    break;
                }

                var scanPdfPath = DocumentScanEngine.ExportToA4Pdf(request.ScanPages, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: scanPdfPath);
                break;

            case "zip_folder":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار المجلد غير محدد.");
                    break;
                }

                var folderZipPath = FolderToolsEngine.ZipFolder(request.FilePath, request.Password, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: folderZipPath);
                break;

            case "sort_folder":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار المجلد غير محدد.");
                    break;
                }

                var sortMoves = FolderToolsEngine.SortFolder(request.FilePath, request.SortMode ?? "Type");
                response = WorkerResponse.Ok(requestId, pageCount: sortMoves.Count, movedFiles: sortMoves);
                break;

            case "merge_folder_pdf":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار المجلد غير محدد.");
                    break;
                }

                var folderPdfPath = FolderToolsEngine.MergeFolderToPdf(request.FilePath, request.OutputFilePath, request.CustomOutputDirectory);
                response = WorkerResponse.Ok(requestId, outputFilePath: folderPdfPath);
                break;

            case "flatten_folder":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار المجلد غير محدد.");
                    break;
                }

                var flattenMoves = FolderToolsEngine.FlattenFolder(request.FilePath);
                response = WorkerResponse.Ok(requestId, pageCount: flattenMoves.Count, movedFiles: flattenMoves);
                break;

            case "scan_duplicates":
                if (string.IsNullOrWhiteSpace(request.FilePath))
                {
                    response = WorkerResponse.Fail(requestId, "مسار المجلد غير محدد.");
                    break;
                }

                var (groups, emptyDirs) = FolderToolsEngine.ScanDuplicatesAndEmpty(request.FilePath);
                response = WorkerResponse.Ok(requestId, duplicateGroups: groups, emptyDirectories: emptyDirs);
                break;

            case "clean_duplicates":
                if (request.CleanGroups is not { Count: > 0 } && request.InputFiles is { Count: > 0 })
                {
                    response = WorkerResponse.Fail(requestId, "يلزم تحديد النسخة الأصلية المختارة للبقاء للتحقق من بصمتها قبل الحذف.");
                    break;
                }

                var (recycledCount, deletedDirsCount) = FolderToolsEngine.CleanDuplicatesAndEmpty(
                    request.CleanGroups ?? new List<DuplicateCleanGroup>(),
                    request.EmptyDirectories ?? new List<string>());
                response = WorkerResponse.Ok(
                    requestId,
                    pageCount: recycledCount,
                    deletedDirectoriesCount: deletedDirsCount);
                break;

            case "shutdown":
                response = WorkerResponse.Ok(requestId);
                shouldExit = true;
                break;

            default:
                response = WorkerResponse.Fail(requestId, $"أمر غير معروف: {request.Command}");
                break;
        }
    }
    catch (FolderOperationException fex)
    {
        response = WorkerResponse.Fail(
            requestId,
            fex.Message,
            movedFiles: fex.MovedFiles,
            pageCount: fex.MovedFiles.Count);
    }
    catch (Exception ex)
    {
        response = WorkerResponse.Fail(requestId, ex.Message);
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

static string TryExtractRequestId(string rawJson)
{
    try
    {
        using var doc = JsonDocument.Parse(rawJson);
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "id", StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.String)
                {
                    return prop.Value.GetString() ?? string.Empty;
                }
            }
        }
    }
    catch
    {
        // Ignore malformed JSON; caller will receive empty ID only when JSON itself lacked a readable ID
    }

    return string.Empty;
}

static (string? ZipPath, List<string> FinalFiles, string? FinalDirectory) FinalizeBatchOutput(
    WorkerRequest request,
    IReadOnlyList<string> outputFiles,
    string? createdSubDir = null)
{
    var existingOutputs = outputFiles
        .Where(f => !string.IsNullOrWhiteSpace(f) && File.Exists(f))
        .ToList();

    if (!request.AutoZip || existingOutputs.Count == 0)
    {
        var nonZipDir = !string.IsNullOrWhiteSpace(createdSubDir) && Directory.Exists(createdSubDir)
            ? createdSubDir
            : null;
        return (null, existingOutputs, nonZipDir);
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
        var first = existingOutputs[0];
        var parent = Path.GetDirectoryName(first);
        var name = Path.GetFileNameWithoutExtension(first);
        if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
        {
            desiredZipPath = ResolveUniqueZipPath(parent, $"{name}_مضغوط");
        }
    }

    var createdZip = ZipArchiveEngine.CreateZip(existingOutputs, desiredZipPath);
    if (string.IsNullOrWhiteSpace(createdZip) || !File.Exists(createdZip))
    {
        throw new IOException("تعذر التحقق من وجود ملف الـ ZIP الناتج.");
    }

    var verifiedZipPath = Path.GetFullPath(createdZip);

    if (!request.DeleteIntermediateFiles)
    {
        var surviving = existingOutputs.Where(File.Exists).ToList();
        var activeDir = !string.IsNullOrWhiteSpace(createdSubDir) && Directory.Exists(createdSubDir)
            ? createdSubDir
            : (createdSubDir is not null ? Path.GetDirectoryName(verifiedZipPath) : null);
        return (verifiedZipPath, surviving, activeDir);
    }

    foreach (var f in existingOutputs)
    {
        try
        {
            var full = Path.GetFullPath(f);
            if (!string.Equals(full, verifiedZipPath, StringComparison.OrdinalIgnoreCase) && File.Exists(full))
            {
                File.Delete(full);
            }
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

    if (!File.Exists(verifiedZipPath))
    {
        throw new IOException("ملف الـ ZIP الناتج غير موجود بعد حذف الملفات الوسيطة.");
    }

    var finalDir = createdSubDir is null
        ? null
        : (Directory.Exists(createdSubDir) ? createdSubDir : Path.GetDirectoryName(verifiedZipPath));

    return (verifiedZipPath, new List<string> { verifiedZipPath }, finalDir);
}

static string ResolveUniqueZipPath(string directory, string baseName)
{
    var candidate = Path.Combine(directory, $"{baseName}.zip");
    var counter = 2;
    while (File.Exists(candidate) || Directory.Exists(candidate))
    {
        candidate = Path.Combine(directory, $"{baseName} ({counter}).zip");
        counter++;
    }
    return candidate;
}
