using System.IO;
using System.Text;
using System.Windows;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.FileSystem;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class OcrResultWindow : FluentWindow
{
    private readonly IReadOnlyList<string> _paths;
    private readonly bool _isPdf;
    private readonly Action<string>? _onSavedTxt;

    public OcrResultWindow(IReadOnlyList<string> paths, bool isPdf, Action<string>? onSavedTxt = null)
    {
        InitializeComponent();
        _paths = paths;
        _isPdf = isPdf;
        _onSavedTxt = onSavedTxt;
        FileHeaderText.Text = paths.Count == 1
            ? Path.GetFileName(paths[0])
            : $"{paths.Count} صور";

        var langs = OcrService.GetAvailableLanguages();
        LanguageCombo.ItemsSource = langs;
        if (langs.Count > 0)
        {
            LanguageCombo.SelectedIndex = 0;
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await ExecuteOcrAsync();

    private async void RunOcr_Click(object sender, RoutedEventArgs e) => await ExecuteOcrAsync();

    private async Task ExecuteOcrAsync()
    {
        var selectedTag = LanguageCombo.SelectedValue as string;
        try
        {
            RunOcrBtn.IsEnabled = false;
            CopyBtn.IsEnabled = false;
            SaveTxtBtn.IsEnabled = false;
            StatusText.Text = "جارٍ التعرف الضوئي على النص (OCR)...";

            string text;
            if (_isPdf)
            {
                var progress = new Progress<(int Current, int Total)>(p =>
                    StatusText.Text = $"جارٍ قراءة الصفحة {p.Current} من {p.Total}...");
                text = await OcrService.RecognizePdfAsync(_paths[0], selectedTag, progress);
            }
            else if (_paths.Count == 1)
            {
                text = await OcrService.RecognizeImageFileAsync(_paths[0], selectedTag);
            }
            else
            {
                var sb = new StringBuilder();
                for (var i = 0; i < _paths.Count; i++)
                {
                    StatusText.Text = $"جارٍ قراءة الصورة {i + 1} من {_paths.Count}...";
                    var part = await OcrService.RecognizeImageFileAsync(_paths[i], selectedTag);
                    sb.AppendLine($"--- {Path.GetFileName(_paths[i])} ---");
                    sb.AppendLine(string.IsNullOrWhiteSpace(part) ? "(لا يوجد نص)" : part);
                    sb.AppendLine();
                }
                text = sb.ToString().Trim();
            }

            ResultTextBox.Text = string.IsNullOrWhiteSpace(text)
                ? "لم يتم العثور على نص واضح؛ جرّب تغيير لغة الاستخراج من القائمة أعلاه."
                : text;
            StatusText.Text = "اكتمل استخراج النص بنجاح.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذر استخراج النص: {ex.Message}";
        }
        finally
        {
            RunOcrBtn.IsEnabled = true;
            CopyBtn.IsEnabled = true;
            SaveTxtBtn.IsEnabled = true;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ResultTextBox.Text))
        {
            Clipboard.SetText(ResultTextBox.Text);
            StatusText.Text = "تم نسخ النص إلى الحافظة.";
        }
    }

    private void SaveTxt_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ResultTextBox.Text)) return;

        var first = _paths[0];
        var dir = Path.GetDirectoryName(first) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var baseName = Path.GetFileNameWithoutExtension(first);
        var outPath = FileHelper.ResolveUniquePath(dir, $"{baseName}_نص", ".txt");

        File.WriteAllText(outPath, ResultTextBox.Text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        StatusText.Text = $"تم الحفظ: {Path.GetFileName(outPath)}";
        _onSavedTxt?.Invoke(outPath);
    }
}
