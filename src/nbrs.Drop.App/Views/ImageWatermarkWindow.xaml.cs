using System.IO;
using System.Windows;
using System.Windows.Controls;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class ImageWatermarkWindow : FluentWindow
{
    private readonly IReadOnlyList<string> _imagePaths;
    private readonly Action<string, string?> _onCompleted;

    public ImageWatermarkWindow(IReadOnlyList<string> imagePaths, Action<string, string?> onCompleted)
    {
        InitializeComponent();
        _imagePaths = imagePaths;
        _onCompleted = onCompleted;
        CountHeaderText.Text = imagePaths.Count == 1
            ? Path.GetFileName(imagePaths[0])
            : $"{imagePaths.Count} صور محددة";
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityLabel is not null)
        {
            OpacityLabel.Text = $"الشفافية: {(int)Math.Round(OpacitySlider.Value * 100)}%";
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(WatermarkTextBox.Text))
        {
            StatusText.Text = "يرجى إدخال نص العلامة المائية.";
            return;
        }

        var posTag = (PositionCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "BottomRight";
        var options = new ImageWatermarkOptions(
            WatermarkTextBox.Text.Trim(),
            (float)OpacitySlider.Value,
            -30f,
            posTag);

        try
        {
            ApplyButton.IsEnabled = false;
            StatusText.Text = "جارٍ إضافة العلامة المائية...";

            var proc = SettingsService.Current.Processing;
            var (zipPath, outputs) = await WorkerHostService.ExecuteAsync(w => w.WatermarkImagesAsync(
                _imagePaths.ToList(),
                options,
                proc.AutoZipOutput,
                proc.DeleteIntermediateFilesOnAutoZip));

            if (!string.IsNullOrEmpty(zipPath) && File.Exists(zipPath))
            {
                _onCompleted(zipPath, $"تمت إضافة العلامة المائية وضغط {outputs.Count} ملفات في ZIP");
            }
            else if (outputs.Count >= 1)
            {
                _onCompleted(outputs[0], outputs.Count > 1 ? $"تمت معالجة {outputs.Count} صور بنجاح" : null);
            }

            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"حدث خطأ: {ex.Message}";
            ApplyButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
