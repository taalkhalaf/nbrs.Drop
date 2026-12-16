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
        AutoUpdateCheckBox.IsChecked = general.CheckForUpdatesOnStartup;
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
        SelectComboByTag(ExpiryCombo, string.IsNullOrWhiteSpace(supa.DefaultLinkExpiry) ? "24h" : supa.DefaultLinkExpiry);

        if (supa.IsConfigured)
        {
            SettingsStatusText.Text = "تم تحميل الإعدادات المشفرة بنجاح.";
        }

        var gemini = SettingsService.Current.Gemini;
        SelectComboByTag(GeminiModelCombo, string.IsNullOrWhiteSpace(gemini.Model) ? "gemini-2.5-flash" : gemini.Model);
        if (gemini.IsConfigured)
        {
            GeminiStatusText.Text = "تم ربط مفتاح Gemini API وتشفيره محلياً بنجاح.";
        }

        AboutVersionText.Text = $"الإصدار v{UpdateService.GetCurrentVersionDisplay()} • أداة ويندوز محلية خفيفة للـ PDF والصور والمجلدات";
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
            CustomOutputFolderBox.Text,
            AutoUpdateCheckBox.IsChecked == true);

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

    private bool _isTestingConnection;
    private bool _isTestingGemini;
    private bool _isDeletingHistory;
    private bool _isCheckingUpdates;

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        if (_isTestingConnection)
        {
            return;
        }

        try
        {
            var enteredUrl = SettingsService.NormalizeProjectUrl(
                ProjectUrlBox.Text,
                validateHttps: !string.IsNullOrWhiteSpace(ProjectUrlBox.Text));

            if (string.IsNullOrWhiteSpace(enteredUrl))
            {
                SettingsStatusText.Text = "يرجى إدخال رابط المشروع (Project URL) أولاً.";
                return;
            }

            string key;
            if (string.IsNullOrWhiteSpace(ApiKeyBox.Password))
            {
                if (!SettingsService.CanReuseSavedApiKeyForUrl(enteredUrl))
                {
                    var hasPrevUrl = !string.IsNullOrWhiteSpace(SettingsService.Current.Supabase.ProjectUrl);
                    SettingsStatusText.Text = hasPrevUrl
                        ? "تم تغيير رابط المشروع (Project URL)؛ يرجى إدخال مفتاح الـ API الخاص بالمشروع الجديد."
                        : "يرجى إدخال مفتاح الـ API لاختبار الاتصال.";
                    return;
                }

                key = SettingsService.GetDecryptedApiKey(enteredUrl);
            }
            else
            {
                key = ApiKeyBox.Password;
            }

            _isTestingConnection = true;
            TestBtn.IsEnabled = false;
            SaveSupabaseBtn.IsEnabled = false;
            SettingsStatusText.Text = "جارٍ اختبار الاتصال بـ Supabase Storage...";
            await SupabaseStorageService.TestConnectionAsync(enteredUrl, BucketNameBox.Text, key);
            SettingsStatusText.Text = "تم الاتصال بنجاح! البيانات صالحة.";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = ex.Message;
        }
        finally
        {
            _isTestingConnection = false;
            TestBtn.IsEnabled = true;
            SaveSupabaseBtn.IsEnabled = true;
        }
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_isTestingConnection)
        {
            return;
        }

        try
        {
            var expiry = (ExpiryCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "24h";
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
            if (string.IsNullOrWhiteSpace(item.ShareUrl))
            {
                HistoryStatusText.Text = $"لا يتوفر رابط مشاركة محفوظ لملف «{item.FileName}».";
                return;
            }

            try
            {
                Clipboard.SetText(item.ShareUrl);
                HistoryStatusText.Text = $"تم نسخ رابط «{item.FileName}» إلى الحافظة.";
            }
            catch
            {
                HistoryStatusText.Text = "تعذر نسخ الرابط إلى الحافظة حالياً، يرجى المحاولة مرة أخرى.";
            }
        }
    }

    private async void DeleteHistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (_isDeletingHistory || sender is not FrameworkElement { Tag: UploadHistoryItem item } btn)
        {
            return;
        }

        try
        {
            _isDeletingHistory = true;
            btn.IsEnabled = false;
            HistoryStatusText.Text = $"جارٍ حذف «{item.FileName}» من السحابة...";
            await SupabaseStorageService.DeleteFileAsync(item);
            SettingsService.RemoveUploadHistory(item.Id);
            RefreshHistory();
            HistoryStatusText.Text = $"تم حذف «{item.FileName}» من السحابة ومن السجل.";
        }
        catch (Exception ex)
        {
            btn.IsEnabled = true;
            HistoryStatusText.Text = $"تعذر الحذف: {ex.Message}";
        }
        finally
        {
            _isDeletingHistory = false;
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_isCheckingUpdates)
        {
            return;
        }

        try
        {
            _isCheckingUpdates = true;
            CheckUpdatesBtn.IsEnabled = false;
            AboutUpdateStatusText.Text = "جارٍ التحقق من وجود تحديثات عبر GitHub...";

            var result = await UpdateService.CheckForUpdatesAsync();
            switch (result.Status)
            {
                case UpdateCheckStatus.UpToDate:
                    AboutUpdateStatusText.Text = $"أنت على أحدث إصدار (v{result.CurrentVersionDisplay}).";
                    break;

                case UpdateCheckStatus.UpdateAvailable when result.Release is not null:
                    AboutUpdateStatusText.Text = $"يتوفر إصدار جديد (v{result.Release.VersionDisplay})!";
                    UpdateWindow.ShowSingle(result.Release, result.CurrentVersionDisplay);
                    break;

                default:
                    AboutUpdateStatusText.Text = result.StatusMessage ?? "تعذر التحقق من التحديثات حالياً.";
                    break;
            }
        }
        catch (Exception ex)
        {
            AboutUpdateStatusText.Text = $"تعذر التحقق من التحديثات: {ex.Message}";
        }
        finally
        {
            _isCheckingUpdates = false;
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private async void TestGemini_Click(object sender, RoutedEventArgs e)
    {
        if (_isTestingGemini) return;

        var key = string.IsNullOrWhiteSpace(GeminiApiKeyBox.Password)
            ? SettingsService.GetDecryptedGeminiApiKey()
            : GeminiApiKeyBox.Password;
        var model = (GeminiModelCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "gemini-2.5-flash";

        try
        {
            _isTestingGemini = true;
            TestGeminiBtn.IsEnabled = false;
            SaveGeminiBtn.IsEnabled = false;
            GeminiStatusText.Text = "جارٍ اختبار الاتصال بـ Gemini API...";
            await GeminiOcrService.TestConnectionAsync(key, model);
            GeminiStatusText.Text = "تم الاتصال بنجاح! مفتاح Gemini صالح وجاهز.";
        }
        catch (Exception ex)
        {
            GeminiStatusText.Text = ex.Message;
        }
        finally
        {
            _isTestingGemini = false;
            TestGeminiBtn.IsEnabled = true;
            SaveGeminiBtn.IsEnabled = true;
        }
    }

    private void SaveGemini_Click(object sender, RoutedEventArgs e)
    {
        var model = (GeminiModelCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "gemini-2.5-flash";
        SettingsService.SaveGeminiSettings(GeminiApiKeyBox.Password, model);
        GeminiApiKeyBox.Password = string.Empty;
        GeminiStatusText.Text = SettingsService.Current.Gemini.IsConfigured
            ? "تم حفظ مفتاح Gemini وتشفيره محلياً بنجاح."
            : "تم حفظ اختيار النموذج (لم يتم إدخال مفتاح API بعد).";
    }

    private void ClearGemini_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.ClearGeminiApiKey();
        GeminiApiKeyBox.Password = string.Empty;
        GeminiStatusText.Text = "تم مسح مفتاح Gemini API المحفوظ.";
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
