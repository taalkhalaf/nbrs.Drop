using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using nbrs.Drop.App.Services;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class SettingsWindow : FluentWindow
{
    private readonly Action? _onGeneralSettingsChanged;

    public SettingsWindow(Action? onGeneralSettingsChanged = null)
    {
        InitializeComponent();
        _onGeneralSettingsChanged = onGeneralSettingsChanged;
        LoadCurrentSettings();
        RefreshHistory();
    }

    private void LoadCurrentSettings()
    {
        var general = SettingsService.Current.General;
        StartupCheckBox.IsChecked = general.LaunchAtStartup || SettingsService.IsStartupEnabledInRegistry();
        OpacitySlider.Value = Math.Clamp(general.IdleOpacity, 0.50, 1.0);
        OpacityLabel.Text = $"شفافية الأيقونة في وضع الخمول: {(int)Math.Round(OpacitySlider.Value * 100)}%";

        SelectComboByTag(DragOutDurationCombo, general.DragOutDurationSeconds.ToString());
        SaveCustomRadio.IsChecked = general.UseCustomOutputFolder;
        SaveBesideRadio.IsChecked = !general.UseCustomOutputFolder;
        CustomOutputFolderBox.Text = general.CustomOutputFolder;
        CustomFolderRow.Visibility = general.UseCustomOutputFolder ? Visibility.Visible : Visibility.Collapsed;

        var proc = SettingsService.Current.Processing;
        AutoZipCheckBox.IsChecked = proc.AutoZipOutput;
        DeleteIntermediateCheckBox.IsChecked = proc.DeleteIntermediateFilesOnAutoZip;
        SelectComboByTag(ImageQualityCombo, proc.ImageQuality.ToString());

        var supa = SettingsService.Current.Supabase;
        ProjectUrlBox.Text = supa.ProjectUrl;
        BucketNameBox.Text = supa.BucketName;
        SelectComboByTag(ExpiryCombo, supa.DefaultLinkExpiry);

        if (supa.IsConfigured)
        {
            SettingsStatusText.Text = "تم تحميل الإعدادات المشفرة بنجاح.";
        }
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                break;
            }
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityLabel is not null)
        {
            OpacityLabel.Text = $"شفافية الأيقونة في وضع الخمول: {(int)Math.Round(OpacitySlider.Value * 100)}%";
        }
    }

    private void SaveLocationRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (CustomFolderRow is not null)
        {
            CustomFolderRow.Visibility = SaveCustomRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void BrowseCustomFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "اختر مجلد الحفظ الافتراضي",
            InitialDirectory = Directory.Exists(CustomOutputFolderBox.Text) ? CustomOutputFolderBox.Text : string.Empty
        };

        if (dialog.ShowDialog(this) == true)
        {
            CustomOutputFolderBox.Text = dialog.FolderName;
        }
    }

    private void SaveGeneral_Click(object sender, RoutedEventArgs e)
    {
        var durTag = (DragOutDurationCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "15";
        var durSec = int.TryParse(durTag, out var d) ? d : 15;

        SettingsService.SaveGeneralSettings(
            StartupCheckBox.IsChecked == true,
            OpacitySlider.Value,
            durSec,
            SaveCustomRadio.IsChecked == true,
            CustomOutputFolderBox.Text);

        _onGeneralSettingsChanged?.Invoke();
        GeneralStatusText.Text = "تم حفظ الإعدادات العامة وتطبيقها فوراً.";
    }

    private void SaveProcessing_Click(object sender, RoutedEventArgs e)
    {
        var qTag = (ImageQualityCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "90";
        var quality = int.TryParse(qTag, out var q) ? q : 90;

        SettingsService.SaveProcessingSettings(
            AutoZipCheckBox.IsChecked == true,
            quality,
            DeleteIntermediateCheckBox.IsChecked == true);

        ProcessingStatusText.Text = "تم حفظ إعدادات المعالجة والضغط التلقائي.";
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
        try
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
        catch (Exception ex)
        {
            SettingsStatusText.Text = ex.Message;
        }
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

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://github.com/taalkhalaf/nbrs.Drop",
            UseShellExecute = true
        });
    }

    private void OpenAppDataFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SettingsService.AppDataFolder);
        Process.Start(new ProcessStartInfo
        {
            FileName = SettingsService.AppDataFolder,
            UseShellExecute = true
        });
    }
}
