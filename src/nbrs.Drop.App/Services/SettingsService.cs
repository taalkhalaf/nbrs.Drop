using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace nbrs.Drop.App.Services;

public sealed class GeneralSettings
{
    public bool LaunchAtStartup { get; set; }
    public double IdleOpacity { get; set; } = 0.86;
    public int DragOutDurationSeconds { get; set; } = 15;
    public bool UseCustomOutputFolder { get; set; }
    public string CustomOutputFolder { get; set; } = string.Empty;
}

public sealed class ProcessingSettings
{
    public bool AutoZipOutput { get; set; }
    public int ImageQuality { get; set; } = 90;
    public bool DeleteIntermediateFilesOnAutoZip { get; set; }
}

public sealed class SupabaseSettings
{
    public string ProjectUrl { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string EncryptedApiKey { get; set; } = string.Empty;
    public string DefaultLinkExpiry { get; set; } = "Public";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ProjectUrl) &&
        !string.IsNullOrWhiteSpace(BucketName) &&
        !string.IsNullOrWhiteSpace(EncryptedApiKey);
}

public sealed class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public ProcessingSettings Processing { get; set; } = new();
    public SupabaseSettings Supabase { get; set; } = new();
}

public sealed class UploadHistoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = string.Empty;
    public string ObjectPath { get; set; } = string.Empty;
    public string ShareUrl { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; } = DateTime.Now;
    public string ExpiryLabel { get; set; } = "رابط عام دائم";
}

/// <summary>
/// Persists application settings and upload history in %AppData%\nbrs.Drop\ with DPAPI key encryption.
/// </summary>
public static class SettingsService
{
    private const int MaxHistoryItems = 20;
    private const string StartupRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupAppValueName = "nbrs.Drop";

    public static string AppDataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "nbrs.Drop");

    private static readonly string SettingsPath = Path.Combine(AppDataFolder, "settings.json");
    private static readonly string HistoryPath = Path.Combine(AppDataFolder, "upload_history.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly object FileIoLock = new();
    private static AppSettings? _cachedSettings;
    private static List<UploadHistoryItem>? _cachedHistory;

    public static AppSettings Current => _cachedSettings ??= LoadSettings();
    public static IReadOnlyList<UploadHistoryItem> History => _cachedHistory ??= LoadHistory();

    public static void SaveAll()
    {
        lock (FileIoLock)
        {
            WriteAtomic(SettingsPath, JsonSerializer.Serialize(Current, JsonOptions));
        }
    }

    public static void SaveGeneralSettings(
        bool launchAtStartup,
        double idleOpacity,
        int dragOutDurationSeconds,
        bool useCustomOutputFolder,
        string customOutputFolder)
    {
        var general = Current.General;
        general.LaunchAtStartup = launchAtStartup;
        general.IdleOpacity = Math.Clamp(idleOpacity, 0.50, 1.0);
        general.DragOutDurationSeconds = dragOutDurationSeconds is 10 or 15 or 30 ? dragOutDurationSeconds : 15;
        general.UseCustomOutputFolder = useCustomOutputFolder;
        general.CustomOutputFolder = customOutputFolder.Trim();

        ApplyStartupRegistry(launchAtStartup);
        SaveAll();
    }

    public static void SaveProcessingSettings(
        bool autoZipOutput,
        int imageQuality,
        bool deleteIntermediateFilesOnAutoZip)
    {
        var proc = Current.Processing;
        proc.AutoZipOutput = autoZipOutput;
        proc.ImageQuality = imageQuality is 90 or 78 or 65 ? imageQuality : 90;
        proc.DeleteIntermediateFilesOnAutoZip = deleteIntermediateFilesOnAutoZip;
        SaveAll();
    }

    public static void SaveSupabaseSettings(string projectUrl, string bucketName, string plainApiKey, string defaultLinkExpiry)
    {
        var normalizedUrl = projectUrl.Trim().TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(normalizedUrl))
        {
            if (normalizedUrl.EndsWith("/storage/v1", StringComparison.OrdinalIgnoreCase))
            {
                normalizedUrl = normalizedUrl[..^"/storage/v1".Length].TrimEnd('/');
            }

            if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("يجب أن يبدأ رابط Project URL ببروتوكول https:// الصالح.");
            }
        }

        var settings = Current;
        settings.Supabase.ProjectUrl = normalizedUrl;
        settings.Supabase.BucketName = bucketName.Trim();
        settings.Supabase.DefaultLinkExpiry = defaultLinkExpiry;

        if (!string.IsNullOrEmpty(plainApiKey))
        {
            settings.Supabase.EncryptedApiKey = EncryptWithDpapi(plainApiKey.Trim());
        }

        SaveAll();
    }

    public static bool IsStartupEnabledInRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRunKeyPath, writable: false);
            return key?.GetValue(StartupAppValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyStartupRegistry(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRunKeyPath, writable: true);
            if (key is null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(StartupAppValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(StartupAppValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry permission issues
        }
    }

    public static string GetDecryptedApiKey()
    {
        var encrypted = Current.Supabase.EncryptedApiKey;
        if (string.IsNullOrWhiteSpace(encrypted))
        {
            return string.Empty;
        }

        byte[]? plainBytes = null;
        try
        {
            var encryptedBytes = Convert.FromBase64String(encrypted);
            plainBytes = ProtectedData.Unprotect(encryptedBytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
    }

    public static void AddUploadHistory(UploadHistoryItem item)
    {
        var history = _cachedHistory ??= LoadHistory();
        history.Insert(0, item);
        if (history.Count > MaxHistoryItems)
        {
            history.RemoveRange(MaxHistoryItems, history.Count - MaxHistoryItems);
        }

        SaveHistory(history);
    }

    public static void RemoveUploadHistory(string id)
    {
        var history = _cachedHistory ??= LoadHistory();
        history.RemoveAll(h => h.Id == id);
        SaveHistory(history);
    }

    private static string EncryptWithDpapi(string plainText)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        try
        {
            var protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    private static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch
        {
            // Fallback to default settings
        }

        return new AppSettings();
    }

    private static List<UploadHistoryItem> LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryPath))
            {
                var json = File.ReadAllText(HistoryPath, Encoding.UTF8);
                return JsonSerializer.Deserialize<List<UploadHistoryItem>>(json, JsonOptions) ?? new List<UploadHistoryItem>();
            }
        }
        catch
        {
            // Fallback to empty list
        }

        return new List<UploadHistoryItem>();
    }

    private static void SaveHistory(List<UploadHistoryItem> history)
    {
        lock (FileIoLock)
        {
            WriteAtomic(HistoryPath, JsonSerializer.Serialize(history, JsonOptions));
        }
    }

    private static void WriteAtomic(string targetPath, string content)
    {
        Directory.CreateDirectory(AppDataFolder);
        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, Encoding.UTF8);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }
}
