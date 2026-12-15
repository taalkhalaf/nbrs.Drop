using System.Diagnostics;
using nbrs.Drop.Core.Classification;
using nbrs.Drop.Core.FileSystem;
using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Core.Models;
using nbrs.Drop.Core.Templates;
using nbrs.Drop.Engines.FileSystem;
using nbrs.Drop.Engines.Imaging;
using SkiaSharp;

namespace nbrs.Drop.Tests;

public sealed class CoreTests
{
    [Fact]
    public void ParseNameList_JoinsTabsWithinSingleRow_AndSplitsLines()
    {
        var input = "أحمد\tالعتيبي\r\nسارة\tالقحطاني\n\nخالد الدوسري";
        var result = SmartNamingTemplate.ParseNameList(input);

        Assert.Equal(3, result.Count);
        Assert.Equal("أحمد العتيبي", result[0]);
        Assert.Equal("سارة القحطاني", result[1]);
        Assert.Equal("خالد الدوسري", result[2]);
    }

    [Fact]
    public void Format_SanitizesReservedDeviceNames_AndTrailingDots()
    {
        Assert.Equal("_CON", SmartNamingTemplate.Format("", "CON", 1));
        Assert.Equal("_nul", SmartNamingTemplate.Format("", "nul", 1));
        Assert.Equal("شهادة", SmartNamingTemplate.Format("", "شهادة...", 1));
        Assert.Equal("شهادة - أحمد - 03", SmartNamingTemplate.Format("شهادة - [الاسم] - [الرقم]", "أحمد:?", 3));
    }

    [Fact]
    public void BatchRename_BuildPreviewAndApply_AvoidsCollisions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nbrs_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var f1 = Path.Combine(tempDir, "a.txt");
            var f2 = Path.Combine(tempDir, "b.txt");
            File.WriteAllText(f1, "1");
            File.WriteAllText(f2, "2");

            var preview = BatchRenameEngine.BuildPreview(new[] { f1, f2 }, "doc", null, false, true);
            Assert.Equal(2, preview.Count);
            Assert.Equal("doc_a_01.txt", preview[0].NewFileName);
            Assert.Equal("doc_b_02.txt", preview[1].NewFileName);

            var moves = BatchRenameEngine.Apply(preview);
            Assert.Equal(2, moves.Count);
            Assert.True(File.Exists(preview[0].TargetPath));
            Assert.True(File.Exists(preview[1].TargetPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FileContextClassifier_DetectsSinglePdfAndImagesAndFolder()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nbrs_cls_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var pdf = Path.Combine(tempDir, "file.pdf");
            var img = Path.Combine(tempDir, "pic.webp");
            File.WriteAllText(pdf, "pdf");
            File.WriteAllText(img, "img");

            Assert.Equal(DroppedItemKind.SinglePdf, FileContextClassifier.Classify(new[] { pdf }).Kind);
            Assert.Equal(DroppedItemKind.Images, FileContextClassifier.Classify(new[] { img }).Kind);
            Assert.Equal(DroppedItemKind.Folder, FileContextClassifier.Classify(new[] { tempDir }).Kind);
            Assert.Equal(DroppedItemKind.MultipleFiles, FileContextClassifier.Classify(new[] { pdf, img }).Kind);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FileHelper_FormatSize_FormatsKbAndMb()
    {
        Assert.Equal("512 KB", FileHelper.FormatSize(512 * 1024));
        Assert.Equal("2.5 MB", FileHelper.FormatSize((long)(2.5 * 1024 * 1024)));
    }

    [Fact]
    public void CreateZip_And_EncryptedZipFolder_PreservePreExistingTargetOnFailure()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nbrs_zip_safe_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var srcDir = Path.Combine(tempDir, "src");
            Directory.CreateDirectory(srcDir);
            var inputFile = Path.Combine(srcDir, "sample.txt");
            File.WriteAllText(inputFile, "hello");

            var existingZip = Path.Combine(tempDir, "existing.zip");
            File.WriteAllText(existingZip, "SENTINEL_ORIGINAL_ARCHIVE");

            Assert.Throws<IOException>(() => ZipArchiveEngine.CreateZip(new[] { inputFile }, existingZip));
            Assert.True(File.Exists(existingZip));
            Assert.Equal("SENTINEL_ORIGINAL_ARCHIVE", File.ReadAllText(existingZip));

            Assert.Throws<IOException>(() => FolderToolsEngine.ZipFolder(srcDir, "Pass#123", existingZip));
            Assert.True(File.Exists(existingZip));
            Assert.Equal("SENTINEL_ORIGINAL_ARCHIVE", File.ReadAllText(existingZip));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SortFolder_ReturnsMovedFilesInException_WhenMidwayDirectoryCreationFails()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nbrs_sort_partial_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var firstFile = Path.Combine(tempDir, "01_notes.txt");
            var secondFile = Path.Combine(tempDir, "02_report.pdf");
            File.WriteAllText(firstFile, "notes");
            File.WriteAllText(secondFile, "pdf");

            // Create a conflicting file named "PDF" so creating the "PDF" target directory fails mid-way
            File.WriteAllText(Path.Combine(tempDir, "PDF"), "blocker");

            var ex = Assert.Throws<FolderOperationException>(() => FolderToolsEngine.SortFolder(tempDir, "Type"));
            Assert.NotEmpty(ex.MovedFiles);
            Assert.Contains(ex.MovedFiles, m => string.Equals(m.SourcePath, firstFile, StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(secondFile));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CleanDuplicatesAndEmpty_ReverifiesKeeperHash_AndCountsActualDeletedDirectories()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nbrs_dup_safe_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var keeper = Path.Combine(tempDir, "orig.txt");
            var dup = Path.Combine(tempDir, "copy.txt");
            File.WriteAllText(keeper, "same-content");
            File.WriteAllText(dup, "same-content");

            var realEmpty = Path.Combine(tempDir, "empty_real");
            var nonEmpty = Path.Combine(tempDir, "not_empty");
            var ghostEmpty = Path.Combine(tempDir, "missing_dir");
            Directory.CreateDirectory(realEmpty);
            Directory.CreateDirectory(nonEmpty);
            File.WriteAllText(Path.Combine(nonEmpty, "keep.txt"), "x");

            var (groups, _) = FolderToolsEngine.ScanDuplicatesAndEmpty(tempDir);
            Assert.Single(groups);

            // Modify keeper after scan -> duplicate must NOT be deleted!
            File.WriteAllText(keeper, "modified-after-scan");

            var cleanGroup = new DuplicateCleanGroup(keeper, groups[0].Sha256Hash, new List<string> { dup });
            var (recycled, deletedDirs) = FolderToolsEngine.CleanDuplicatesAndEmpty(
                new[] { cleanGroup },
                new[] { realEmpty, nonEmpty, ghostEmpty });

            Assert.Equal(0, recycled);
            Assert.True(File.Exists(dup));
            Assert.Equal(1, deletedDirs);
            Assert.False(Directory.Exists(realEmpty));
            Assert.True(Directory.Exists(nonEmpty));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FolderTools_And_Zip_ExcludeReparsePointJunctions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nbrs_reparse_{Guid.NewGuid():N}");
        var workDir = Path.Combine(tempDir, "work");
        var externalDir = Path.Combine(tempDir, "external");
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(externalDir);

        var junctionPath = Path.Combine(workDir, "linked_junction");
        try
        {
            var realFile = Path.Combine(workDir, "real.txt");
            var externalFile = Path.Combine(externalDir, "secret.txt");
            File.WriteAllText(realFile, "identical-payload");
            File.WriteAllText(externalFile, "identical-payload");

            using (var proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{externalDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            }))
            {
                proc?.WaitForExit();
            }

            if (Directory.Exists(junctionPath))
            {
                var (dupGroups, _) = FolderToolsEngine.ScanDuplicatesAndEmpty(workDir);
                Assert.Empty(dupGroups);

                var moves = FolderToolsEngine.FlattenFolder(workDir);
                Assert.Empty(moves);
                Assert.True(File.Exists(externalFile));
            }
        }
        finally
        {
            if (Directory.Exists(junctionPath))
            {
                Directory.Delete(junctionPath, recursive: false);
            }
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ImageTools_ResizeAndStripExif_PreserveBmpAndJpegFormats()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nbrs_img_fmt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var pngSeed = Path.Combine(tempDir, "seed.png");
            using (var bmp = new SKBitmap(80, 40, SKColorType.Bgra8888, SKAlphaType.Opaque))
            {
                bmp.Erase(new SKColor(30, 144, 255));
                using var img = SKImage.FromBitmap(bmp);
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                using var fs = File.Create(pngSeed);
                data.SaveTo(fs);
            }

            // Convert seed PNG to BMP, then test Resize and StripExif on the BMP file
            var convertedBmp = ImageToolsEngine.ConvertFormat(new[] { pngSeed }, "bmp")[0];
            Assert.Equal(".bmp", Path.GetExtension(convertedBmp), ignoreCase: true);

            var resizedBmp = ImageToolsEngine.Resize(new[] { convertedBmp }, "50%")[0];
            Assert.Equal(".bmp", Path.GetExtension(resizedBmp), ignoreCase: true);
            var magic = File.ReadAllBytes(resizedBmp);
            Assert.Equal((byte)'B', magic[0]);
            Assert.Equal((byte)'M', magic[1]);

            using (var decoded = SKBitmap.Decode(resizedBmp))
            {
                Assert.NotNull(decoded);
                Assert.Equal(40, decoded.Width);
                Assert.Equal(20, decoded.Height);
            }

            var strippedBmp = ImageToolsEngine.StripExif(new[] { convertedBmp })[0];
            Assert.Equal(".bmp", Path.GetExtension(strippedBmp), ignoreCase: true);

            var jpegPath = Path.Combine(tempDir, "photo.jpeg");
            using (var bmp = new SKBitmap(60, 60))
            {
                bmp.Erase(SKColors.Coral);
                using var img = SKImage.FromBitmap(bmp);
                using var data = img.Encode(SKEncodedImageFormat.Jpeg, 90);
                using var fs = File.Create(jpegPath);
                data.SaveTo(fs);
            }

            var resizedJpeg = ImageToolsEngine.Resize(new[] { jpegPath }, "50%")[0];
            Assert.Equal(".jpeg", Path.GetExtension(resizedJpeg), ignoreCase: true);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ScanGeometryHelper_RotateCorners90Clockwise_TransformsAndRoundTrips()
    {
        var corners = new List<ScanPoint>
        {
            new(0.10, 0.20), // TL
            new(0.80, 0.20), // TR
            new(0.80, 0.70), // BR
            new(0.10, 0.70)  // BL
        };

        ScanGeometryHelper.RotateCorners90Clockwise(corners);

        Assert.Equal(0.30, corners[0].X, 6);
        Assert.Equal(0.10, corners[0].Y, 6);
        Assert.Equal(0.80, corners[1].X, 6);
        Assert.Equal(0.10, corners[1].Y, 6);
        Assert.Equal(0.80, corners[2].X, 6);
        Assert.Equal(0.80, corners[2].Y, 6);
        Assert.Equal(0.30, corners[3].X, 6);
        Assert.Equal(0.80, corners[3].Y, 6);

        // Three more 90-degree rotations complete 360 degrees back to original coordinates
        ScanGeometryHelper.RotateCorners90Clockwise(corners);
        ScanGeometryHelper.RotateCorners90Clockwise(corners);
        ScanGeometryHelper.RotateCorners90Clockwise(corners);

        Assert.Equal(0.10, corners[0].X, 6);
        Assert.Equal(0.20, corners[0].Y, 6);
        Assert.Equal(0.80, corners[2].X, 6);
        Assert.Equal(0.70, corners[2].Y, 6);
    }
}
