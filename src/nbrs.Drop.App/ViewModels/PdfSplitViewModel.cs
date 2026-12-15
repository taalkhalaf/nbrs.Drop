using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using nbrs.Drop.Core.Models;
using nbrs.Drop.Core.Templates;

namespace nbrs.Drop.App.ViewModels;

public partial class PdfSplitViewModel : ObservableObject
{
    [ObservableProperty]
    private string _sourceFilePath = string.Empty;

    [ObservableProperty]
    private string _sourceFileName = "لم يتم اختيار ملف";

    [ObservableProperty]
    private string _outputDirectory = string.Empty;

    [ObservableProperty]
    private string _namingTemplate = "[الاسم]";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _hasStatusMessage;

    [ObservableProperty]
    private bool _hasCompletedOutput;

    [ObservableProperty]
    private string? _completedZipPath;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isDocumentLoaded;

    [ObservableProperty]
    private bool _isPasteOverlayOpen;

    [ObservableProperty]
    private string _pasteBufferText = string.Empty;

    public ObservableCollection<PdfPageItemViewModel> Pages { get; } = new();

    public int IncludedCount => Pages.Count(p => !p.IsExcluded);
    public int TotalCount => Pages.Count;
    public string SummaryText => TotalCount > 0
        ? $"المحدد للحفظ: {IncludedCount} من {TotalCount} صفحات"
        : "اسحب ملف PDF أو اختر ملفاً للمعاينة";

    public string SaveButtonText => IsBusy ? "جارٍ التقسيم..." : $"حفظ الملفات ({IncludedCount})";
    public string OpenOutputButtonText => !string.IsNullOrEmpty(CompletedZipPath) ? "فتح الناتج" : "فتح مجلد الناتج";
    public bool IsNotBusy => !IsBusy;
    public bool CanSave => !IsBusy && IsDocumentLoaded && IncludedCount > 0 && File.Exists(SourceFilePath);

    public PdfSplitViewModel(DroppedContext context)
    {
        if (context.FilePaths.Count > 0 && File.Exists(context.FilePaths[0]))
        {
            SetSourceFile(context.FilePaths[0]);
        }
        else
        {
            SourceFileName = context.DisplayName;
        }
    }

    public void SetSourceFile(string filePath)
    {
        Pages.Clear();
        IsDocumentLoaded = false;

        SourceFilePath = filePath;
        SourceFileName = Path.GetFileName(filePath);

        var general = SettingsService.Current.General;
        var parentDir = general.UseCustomOutputFolder && Directory.Exists(general.CustomOutputFolder)
            ? general.CustomOutputFolder
            : (Path.GetDirectoryName(filePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        var folderName = Path.GetFileNameWithoutExtension(filePath);
        OutputDirectory = Path.Combine(parentDir, folderName);

        CompletedZipPath = null;
        HasCompletedOutput = false;
        HasStatusMessage = false;
        NotifyCountsChanged();
    }

    public void InitializePages(int pageCount)
    {
        Pages.Clear();
        for (var i = 1; i <= pageCount; i++)
        {
            Pages.Add(new PdfPageItemViewModel(i, () => NamingTemplate, NotifyCountsChanged));
        }

        IsDocumentLoaded = pageCount > 0;
        NotifyCountsChanged();
    }

    public List<SplitPageInstruction> BuildSplitInstructions() =>
        Pages
            .Where(p => !p.IsExcluded)
            .Select(p => new SplitPageInstruction(p.PageNumber, p.FormattedBaseName))
            .ToList();

    partial void OnNamingTemplateChanged(string value)
    {
        foreach (var page in Pages)
        {
            page.RefreshFormattedOutput();
        }
    }

    partial void OnCompletedZipPathChanged(string? value)
    {
        OnPropertyChanged(nameof(OpenOutputButtonText));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotBusy));
        OnPropertyChanged(nameof(SaveButtonText));
        OnPropertyChanged(nameof(CanSave));
    }

    partial void OnIsDocumentLoadedChanged(bool value)
    {
        NotifyCountsChanged();
    }

    private void NotifyCountsChanged()
    {
        OnPropertyChanged(nameof(IncludedCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(SaveButtonText));
        OnPropertyChanged(nameof(CanSave));
    }

    public int ApplyNameList(string rawText)
    {
        var names = SmartNamingTemplate.ParseNameList(rawText);
        if (names.Count == 0)
        {
            ShowStatus("لم يتم العثور على أسماء صالحة للصق.", completed: false);
            return 0;
        }

        var targetPages = Pages.Where(p => !p.IsExcluded).ToList();
        var applied = Math.Min(names.Count, targetPages.Count);

        for (var i = 0; i < applied; i++)
        {
            targetPages[i].CustomName = names[i];
        }

        ShowStatus($"تم توزيع {applied} اسم على الصفحات المحددة بنجاح.", completed: false);
        return applied;
    }

    public void ShowStatus(string message, bool completed = false)
    {
        StatusMessage = message;
        HasCompletedOutput = completed;
        HasStatusMessage = !string.IsNullOrWhiteSpace(message);
    }
}
