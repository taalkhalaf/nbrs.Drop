using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace nbrs.Drop.App.Services;

public sealed class GeneralSettings
{
    public bool LaunchAtStartup { get; set; }
    public bool CheckForUpdatesOnStartup { get; set; } = true;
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
    public string ApiKeyProjectUrl { get; set; } = string.Empty;
    public string EncryptedApiKey { get; set; } = string.Empty;
    public string DefaultLinkExpiry { get; set; } = "24h";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ProjectUrl) &&
        !string.IsNullOrWhiteSpace(BucketName) &&
        !string.IsNullOrWhiteSpace(EncryptedApiKey) &&
        SettingsService.UrlsMatch(ProjectUrl, ApiKeyProjectUrl);
}

public sealed class GeminiSettings
{
    public string EncryptedApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-2.5-flash";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(EncryptedApiKey);
}

public sealed class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public ProcessingSettings Processing { get; set; } = new();
    public SupabaseSettings Supabase { get; set; } = new();
    public GeminiSettings Gemini { get; set; } = new();
}

public sealed class UploadHistoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = string.Empty;
    public string ObjectPath { get; set; } = string.Empty;
    public string ProjectUrl { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string ShareUrl { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; } = DateTime.Now;
    public string ExpiryLabel { get; set; } = "صالح 24 ساعة";
}

/// <summary>
/// Persists application settings and upload history in %AppData%\nbrs.Drop\ with URL-bound DPAPI key encryption.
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

    public static string NormalizeProjectUrl(string? projectUrl, bool validateHttps = false)
    {
        var normalized = (projectUrl ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.Empty;
        }

        if (normalized.EndsWith("/storage/v1", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^"/storage/v1".Length].TrimEnd('/');
        }

        if (validateHttps)
        {
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(uri.Host))
            {
                throw new InvalidOperationException("يجب أن يبدأ رابط Project URL ببروتوكول https:// الصالح.");
            }
        }

        return normalized;
    }

    public static bool UrlsMatch(string? urlA, string? urlB)
    {
        var normA = NormalizeProjectUrl(urlA);
        var normB = NormalizeProjectUrl(urlB);
        return !string.IsNullOrEmpty(normA) &&
               string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
    }

    public static bool CanReuseSavedApiKeyForUrl(string? candidateProjectUrl)
    {
        var supa = Current.Supabase;
        return !string.IsNullOrWhiteSpace(supa.EncryptedApiKey) &&
               UrlsMatch(candidateProjectUrl, supa.ApiKeyProjectUrl);
    }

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
        string customOutputFolder,
        bool checkForUpdatesOnStartup = true)
    {
        var general = Current.General;
        general.LaunchAtStartup = launchAtStartup;
        general.CheckForUpdatesOnStartup = checkForUpdatesOnStartup;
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

    public static void SaveGeminiSettings(string plainApiKey, string model)
    {
        var gemini = Current.Gemini;
        gemini.Model = string.IsNullOrWhiteSpace(model) ? "gemini-2.5-flash" : model.Trim();

        var trimmed = (plainApiKey ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            gemini.EncryptedApiKey = EncryptWithDpapi(trimmed, "https://generativelanguage.googleapis.com");
        }

        SaveAll();
    }

    public static void ClearGeminiApiKey()
    {
        Current.Gemini.EncryptedApiKey = string.Empty;
        SaveAll();
    }

    public static string GetDecryptedGeminiApiKey()
    {
        var encrypted = Current.Gemini.EncryptedApiKey;
        if (string.IsNullOrWhiteSpace(encrypted))
        {
            return string.Empty;
        }

        return DecryptInternal(encrypted, "https://generativelanguage.googleapis.com");
    }

    public static void SaveSupabaseSettings(string projectUrl, string bucketName, string plainApiKey, string defaultLinkExpiry)
    {
        var normalizedUrl = NormalizeProjectUrl(projectUrl, validateHttps: !string.IsNullOrWhiteSpace(projectUrl));
        var trimmedKey = (plainApiKey ?? string.Empty).Trim();
        var normalizedExpiry = NormalizeExpiry(defaultLinkExpiry);
        var supa = Current.Supabase;

        if (string.IsNullOrWhiteSpace(normalizedUrl))
        {
            supa.ProjectUrl = string.Empty;
            supa.BucketName = bucketName.Trim();
            supa.DefaultLinkExpiry = normalizedExpiry;
            supa.EncryptedApiKey = string.Empty;
            supa.ApiKeyProjectUrl = string.Empty;
            SaveAll();
            return;
        }

        if (string.IsNullOrEmpty(trimmedKey))
        {
            if (string.IsNullOrWhiteSpace(supa.EncryptedApiKey) || !UrlsMatch(normalizedUrl, supa.ApiKeyProjectUrl))
            {
                var hasPreviousProject = !string.IsNullOrWhiteSpace(supa.ProjectUrl) || !string.IsNullOrWhiteSpace(supa.ApiKeyProjectUrl);
                throw new InvalidOperationException(
                    hasPreviousProject
                        ? "تم تغيير رابط المشروع (Project URL)؛ يرجى إدخال مفتاح الـ API الخاص بالمشروع الجديد."
                        : "يرجى إدخال مفتاح الـ API الخاص بمشروع Supabase.");
            }

            // Re-bind with URL entropy if migrating a legacy key for the exact same project URL
            var existingPlain = DecryptInternal(supa.EncryptedApiKey, normalizedUrl);
            if (string.IsNullOrEmpty(existingPlain))
            {
                throw new InvalidOperationException("تعذر قراءة المفتاح المحفوظ؛ يرجى إعادة إدخال مفتاح الـ API.");
            }

            supa.EncryptedApiKey = EncryptWithDpapi(existingPlain, normalizedUrl);
            supa.ApiKeyProjectUrl = normalizedUrl;
        }
        else
        {
            supa.EncryptedApiKey = EncryptWithDpapi(trimmedKey, normalizedUrl);
            supa.ApiKeyProjectUrl = normalizedUrl;
        }

        supa.ProjectUrl = normalizedUrl;
        supa.BucketName = bucketName.Trim();
        supa.DefaultLinkExpiry = normalizedExpiry;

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

    public static string GetDecryptedApiKey(string? targetProjectUrl = null)
    {
        var supa = Current.Supabase;
        if (string.IsNullOrWhiteSpace(supa.EncryptedApiKey))
        {
            return string.Empty;
        }

        var effectiveTargetUrl = string.IsNullOrWhiteSpace(targetProjectUrl)
            ? NormalizeProjectUrl(supa.ProjectUrl)
            : NormalizeProjectUrl(targetProjectUrl);

        if (string.IsNullOrEmpty(effectiveTargetUrl) || !UrlsMatch(effectiveTargetUrl, supa.ApiKeyProjectUrl))
        {
            return string.Empty;
        }

        return DecryptInternal(supa.EncryptedApiKey, supa.ApiKeyProjectUrl);
    }

    public static void AddUploadHistory(UploadHistoryItem item)
    {
        lock (FileIoLock)
        {
            var history = _cachedHistory ??= LoadHistory();
            history.RemoveAll(h => h.Id == item.Id);
            history.Insert(0, item);
            if (history.Count > MaxHistoryItems)
            {
                history.RemoveRange(MaxHistoryItems, history.Count - MaxHistoryItems);
            }

            WriteAtomic(HistoryPath, JsonSerializer.Serialize(history, JsonOptions));
        }
    }

    public static void UpdateUploadHistory(UploadHistoryItem item)
    {
        lock (FileIoLock)
        {
            var history = _cachedHistory ??= LoadHistory();
            var idx = history.FindIndex(h => h.Id == item.Id);
            if (idx >= 0)
            {
                history[idx] = item;
            }
            else
            {
                history.Insert(0, item);
                if (history.Count > MaxHistoryItems)
                {
                    history.RemoveRange(MaxHistoryItems, history.Count - MaxHistoryItems);
                }
            }

            WriteAtomic(HistoryPath, JsonSerializer.Serialize(history, JsonOptions));
        }
    }

    public static void RemoveUploadHistory(string id)
    {
        lock (FileIoLock)
        {
            var history = _cachedHistory ??= LoadHistory();
            history.RemoveAll(h => h.Id == id);
            WriteAtomic(HistoryPath, JsonSerializer.Serialize(history, JsonOptions));
        }
    }

    private static string NormalizeExpiry(string? expiry) =>
        expiry switch
        {
            "Public" => "Public",
            "7d" => "7d",
            _ => "24h"
        };

    private static byte[] GetUrlEntropy(string normalizedProjectUrl) =>
        Encoding.UTF8.GetBytes(NormalizeProjectUrl(normalizedProjectUrl).ToLowerInvariant());

    private static string EncryptWithDpapi(string plainText, string boundProjectUrl)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var entropy = GetUrlEntropy(boundProjectUrl);
        try
        {
            var protectedBytes = ProtectedData.Protect(plainBytes, entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    private static string DecryptInternal(string encryptedBase64, string boundProjectUrl)
    {
        byte[]? plainBytes = null;
        try
        {
            var encryptedBytes = Convert.FromBase64String(encryptedBase64);
            var entropy = GetUrlEntropy(boundProjectUrl);
            try
            {
                plainBytes = ProtectedData.Unprotect(encryptedBytes, entropy, DataProtectionScope.CurrentUser);
            }
            catch (CryptographicException)
            {
                // Backward-compatible fallback for keys saved prior to URL-entropy binding on the same ProjectUrl
                plainBytes = ProtectedData.Unprotect(encryptedBytes, null, DataProtectionScope.CurrentUser);
            }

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

    private static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                loaded.Supabase.ProjectUrl = NormalizeProjectUrl(loaded.Supabase.ProjectUrl);
                loaded.Supabase.DefaultLinkExpiry = NormalizeExpiry(loaded.Supabase.DefaultLinkExpiry);

                // Migrate legacy settings that did not yet persist ApiKeyProjectUrl
                if (!string.IsNullOrWhiteSpace(loaded.Supabase.EncryptedApiKey) &&
                    string.IsNullOrWhiteSpace(loaded.Supabase.ApiKeyProjectUrl) &&
                    !string.IsNullOrWhiteSpace(loaded.Supabase.ProjectUrl))
                {
                    loaded.Supabase.ApiKeyProjectUrl = loaded.Supabase.ProjectUrl;
                }
                else
                {
                    loaded.Supabase.ApiKeyProjectUrl = NormalizeProjectUrl(loaded.Supabase.ApiKeyProjectUrl);
                }

                return loaded;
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
