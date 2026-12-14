using System.Windows;
using System.Windows.Controls;
using nbrs.Drop.App.Services;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class SettingsWindow : FluentWindow
{
    public SettingsWindow()
    {
        InitializeComponent();
        LoadCurrentSettings();
        RefreshHistory();
    }

    private void LoadCurrentSettings()
    {
        var supa = SettingsService.Current.Supabase;
        ProjectUrlBox.Text = supa.ProjectUrl;
        BucketNameBox.Text = supa.BucketName;

        for (var i = 0; i < ExpiryCombo.Items.Count; i++)
        {
            if (ExpiryCombo.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), supa.DefaultLinkExpiry, StringComparison.OrdinalIgnoreCase))
            {
                ExpiryCombo.SelectedIndex = i;
                break;
            }
        }

        if (supa.IsConfigured)
        {
            SettingsStatusText.Text = "تم تحميل الإعدادات المشفرة بنجاح.";
        }
    }

    private void RefreshHistory()
    {
        HistoryListView.ItemsSource = null;
        HistoryListView.ItemsSource = SettingsService.History.ToList();
        HistoryStatusText.Text = SettingsService.History.Count == 0
            ? "لا توجد عمليات رفع مسجلة حتى الآن."
            : $"عدد الملفات في السجل: {SettingsService.History.Count} (الحد الأقصى 20).";
    }

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        var key = string.IsNullOrWhiteSpace(ApiKeyBox.Password)
            ? SettingsService.GetDecryptedApiKey()
            : ApiKeyBox.Password;

        try
        {
            TestBtn.IsEnabled = false;
            SettingsStatusText.Text = "جارٍ اختبار الاتصال بـ Supabase Storage...";
            await SupabaseStorageService.TestConnectionAsync(ProjectUrlBox.Text, BucketNameBox.Text, key);
            SettingsStatusText.Text = "تم الاتصال بنجاح! البيانات صالحة.";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = ex.Message;
        }
        finally
        {
            TestBtn.IsEnabled = true;
        }
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        var expiry = (ExpiryCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Public";
        SettingsService.SaveSupabaseSettings(
            ProjectUrlBox.Text,
            BucketNameBox.Text,
            ApiKeyBox.Password,
            expiry);

        ApiKeyBox.Password = string.Empty;
        SettingsStatusText.Text = "تم حفظ الإعدادات وتشفير مفتاح الـ API محلياً بنجاح.";
    }

    private void CopyHistoryUrl_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: UploadHistoryItem item })
        {
            Clipboard.SetText(item.ShareUrl);
            HistoryStatusText.Text = $"تم نسخ رابط «{item.FileName}» إلى الحافظة.";
        }
    }

    private async void DeleteHistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: UploadHistoryItem item })
        {
            return;
        }

        try
        {
            HistoryStatusText.Text = $"جارٍ حذف «{item.FileName}» من السحابة...";
            await SupabaseStorageService.DeleteFileAsync(item.ObjectPath);
            SettingsService.RemoveUploadHistory(item.Id);
            RefreshHistory();
            HistoryStatusText.Text = $"تم حذف «{item.FileName}» من السحابة ومن السجل.";
        }
        catch (Exception ex)
        {
            HistoryStatusText.Text = $"تعذر الحذف: {ex.Message}";
        }
    }
}
