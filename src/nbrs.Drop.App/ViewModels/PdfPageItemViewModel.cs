using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using nbrs.Drop.Core.Templates;

namespace nbrs.Drop.App.ViewModels;

public partial class PdfPageItemViewModel : ObservableObject
{
    private readonly Func<string> _getTemplate;
    private readonly Action _onStateChanged;

    [ObservableProperty]
    private string _customName;

    [ObservableProperty]
    private bool _isExcluded;

    [ObservableProperty]
    private ImageSource? _thumbnailImage;

    [ObservableProperty]
    private bool _isLoadingThumbnail = true;

    public int PageNumber { get; }
    public int PageIndex => PageNumber - 1;

    public string FormattedBaseName =>
        SmartNamingTemplate.Format(_getTemplate(), CustomName, PageNumber);

    public string FormattedOutputName => $"{FormattedBaseName}.pdf";

    public string ExcludeButtonText => IsExcluded ? "استعادة" : "استبعاد";
    public bool IsIncluded => !IsExcluded;

    public PdfPageItemViewModel(
        int pageNumber,
        Func<string> getTemplate,
        Action onStateChanged)
    {
        PageNumber = pageNumber;
        _customName = $"صفحة_{pageNumber:D2}";
        _getTemplate = getTemplate;
        _onStateChanged = onStateChanged;
    }

    public void SetThumbnailFromBmp(byte[] bmpBytes)
    {
        using var stream = new MemoryStream(bmpBytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();

        ThumbnailImage = bitmap;
        IsLoadingThumbnail = false;
    }

    partial void OnCustomNameChanged(string value)
    {
        OnPropertyChanged(nameof(FormattedBaseName));
        OnPropertyChanged(nameof(FormattedOutputName));
    }

    partial void OnIsExcludedChanged(bool value)
    {
        OnPropertyChanged(nameof(ExcludeButtonText));
        OnPropertyChanged(nameof(IsIncluded));
        _onStateChanged();
    }

    public void RefreshFormattedOutput()
    {
        OnPropertyChanged(nameof(FormattedBaseName));
        OnPropertyChanged(nameof(FormattedOutputName));
    }

    [RelayCommand]
    private void ToggleExclude()
    {
        IsExcluded = !IsExcluded;
    }
}
