using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.FileSystem;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class OcrResultWindow : FluentWindow
{
    private sealed record OcrLanguageOption(string LanguageTag, string DisplayName);
    private sealed record OcrEngineOption(string EngineId, string DisplayName);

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

        EngineCombo.ItemsSource = new OcrEngineOption[]
        {
            new("tesseract", "Tesseract محلي (عربي + إنجليزي)"),
            new("gemini", "Gemini AI (اختياري بمفتاح)")
        };
        EngineCombo.DisplayMemberPath = nameof(OcrEngineOption.DisplayName);
        EngineCombo.SelectedValuePath = nameof(OcrEngineOption.EngineId);
        EngineCombo.SelectedIndex = 0;

        LanguageCombo.ItemsSource = new OcrLanguageOption[]
        {
            new("ara+eng", "عربي + إنجليزي"),
            new("ara", "العربية فقط"),
            new("eng", "English فقط")
        };
        LanguageCombo.SelectedIndex = 0;
    }

    private void EngineCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageCombo is null) return;
        var isGemini = string.Equals(EngineCombo.SelectedValue as string, "gemini", StringComparison.Ordinal);
        LanguageCombo.IsEnabled = !isGemini;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await ExecuteOcrAsync();

    private async void RunOcr_Click(object sender, RoutedEventArgs e) => await ExecuteOcrAsync();

    private async Task ExecuteOcrAsync()
    {
        var engineId = EngineCombo.SelectedValue as string ?? "tesseract";
        var selectedLang = LanguageCombo.SelectedValue as string ?? "ara+eng";
        var useGemini = string.Equals(engineId, "gemini", StringComparison.Ordinal);

        if (useGemini && !SettingsService.Current.Gemini.IsConfigured)
        {
            StatusText.Text = "لم يتم ربط مفتاح Gemini API بعد.";
            ResultTextBox.Text = "للاستفادة من Gemini AI، افتح الإعدادات ← تبويب «الذكاء الاصطناعي» وأدخل مفتاح Gemini API الخاص بك.\n\nأو اختر «Tesseract محلي» من القائمة أعلاه للعمل بدون إنترنت.";
            return;
        }

        try
        {
            RunOcrBtn.IsEnabled = false;
            EngineCombo.IsEnabled = false;
            LanguageCombo.IsEnabled = false;
            CopyBtn.IsEnabled = false;
            SaveTxtBtn.IsEnabled = false;
            StatusText.Text = useGemini
                ? "جارٍ استخراج النص عبر Gemini AI..."
                : "جارٍ تحسين الصورة واستخراج النص محلياً (Tesseract + OpenCV)...";

            string text;
            if (_isPdf)
            {
                if (useGemini)
                {
                    var progress = new Progress<(int Current, int Total)>(p =>
                        StatusText.Text = $"Gemini AI: جارٍ قراءة الصفحة {p.Current} من {p.Total}...");
                    text = await GeminiOcrService.RecognizePdfAsync(_paths[0], progress);
                }
                else
                {
                    text = await WorkerHostService.ExecuteAsync(w => w.OcrPdfAsync(_paths[0], selectedLang));
                }
            }
            else if (_paths.Count == 1)
            {
                text = useGemini
                    ? await GeminiOcrService.RecognizeImageFileAsync(_paths[0])
                    : await WorkerHostService.ExecuteAsync(w => w.OcrImageAsync(_paths[0], selectedLang));
            }
            else
            {
                var sb = new StringBuilder();
                for (var i = 0; i < _paths.Count; i++)
                {
                    StatusText.Text = $"جارٍ قراءة الصورة {i + 1} من {_paths.Count}...";
                    var path = _paths[i];
                    var part = useGemini
                        ? await GeminiOcrService.RecognizeImageFileAsync(path)
                        : await WorkerHostService.ExecuteAsync(w => w.OcrImageAsync(path, selectedLang));
                    sb.AppendLine($"--- {Path.GetFileName(path)} ---");
                    sb.AppendLine(string.IsNullOrWhiteSpace(part) ? "(لا يوجد نص)" : part);
                    sb.AppendLine();
                }
                text = sb.ToString().Trim();
            }

            ResultTextBox.Text = string.IsNullOrWhiteSpace(text)
                ? "لم يتم العثور على نص واضح؛ جرّب تغيير اللغة أو استخدام Gemini AI من القائمة أعلاه."
                : text;
            StatusText.Text = useGemini
                ? "اكتمل استخراج النص عبر Gemini AI بنجاح."
                : "اكتمل استخراج النص محلياً بنجاح.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذر استخراج النص: {ex.Message}";
        }
        finally
        {
            RunOcrBtn.IsEnabled = true;
            EngineCombo.IsEnabled = true;
            LanguageCombo.IsEnabled = !useGemini;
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
