using nbrs.Drop.Core.Classification;
using nbrs.Drop.Core.FileSystem;
using nbrs.Drop.Core.Models;
using nbrs.Drop.Core.Templates;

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
}
