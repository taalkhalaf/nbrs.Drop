using System.IO;
using System.Windows;
using System.Windows.Controls;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class PdfWatermarkWindow : FluentWindow
{
    private readonly string _pdfPath;
    private readonly Action<string> _onCompleted;

    public PdfWatermarkWindow(string pdfPath, Action<string> onCompleted)
    {
        InitializeComponent();
        _pdfPath = pdfPath;
        _onCompleted = onCompleted;
        FileNameText.Text = Path.GetFileName(pdfPath);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var angleTag = (AngleCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "-35";
        var posTag = (PositionCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "BottomCenter";

        var options = new WatermarkOptions
        {
            WatermarkText = WatermarkTextBox.Text,
            Opacity = (float)OpacitySlider.Value,
            AngleDegrees = float.TryParse(angleTag, out var ang) ? ang : -35f,
            AddPageNumbers = AddNumbersCheckBox.IsChecked == true,
            UseArabicIndicDigits = ArabicDigitsCheckBox.IsChecked == true,
            PageNumberPosition = posTag
        };

        if (string.IsNullOrWhiteSpace(options.WatermarkText) && !options.AddPageNumbers)
        {
            StatusText.Text = "يرجى كتابة نص علامة مائية أو تفعيل ترقيم الصفحات.";
            return;
        }

        try
        {
            ApplyButton.IsEnabled = false;
            StatusText.Text = "جارٍ تطبيق العلامة المائية والترقيم...";

            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await worker.WatermarkPdfAsync(_pdfPath, options);

            _onCompleted(outputPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            ApplyButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
