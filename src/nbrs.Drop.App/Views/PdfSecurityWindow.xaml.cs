using System.IO;
using System.Windows;
using nbrs.Drop.App.Services;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class PdfSecurityWindow : FluentWindow
{
    private readonly string _pdfPath;
    private readonly Action<string> _onCompleted;

    public PdfSecurityWindow(string pdfPath, Action<string> onCompleted)
    {
        InitializeComponent();
        _pdfPath = pdfPath;
        _onCompleted = onCompleted;
        FileNameText.Text = Path.GetFileName(pdfPath);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var action = UnlockRadio.IsChecked == true ? "unlock" : "protect";
        var password = PasswordInput.Password;

        if (action == "protect" && string.IsNullOrEmpty(password))
        {
            StatusText.Text = "يرجى إدخال كلمة مرور لحماية الملف.";
            return;
        }

        try
        {
            ApplyButton.IsEnabled = false;
            StatusText.Text = "جارٍ التنفيذ عبر QPDF...";

            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await worker.SecurityPdfAsync(_pdfPath, action, password);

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
