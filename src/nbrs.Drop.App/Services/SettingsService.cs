using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace nbrs.Drop.App.Services;

public sealed class SupabaseSettings
{
    public string ProjectUrl { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string EncryptedApiKey { get; set; } = string.Empty;
    public string DefaultLinkExpiry { get; set; } = "Public"; // "Public", "24h", "7d"

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ProjectUrl) &&
        !string.IsNullOrWhiteSpace(BucketName) &&
        !string.IsNullOrWhiteSpace(EncryptedApiKey);
}

public sealed class AppSettings
{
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

    private static readonly string AppDataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "nbrs.Drop");

    private static readonly string SettingsPath = Path.Combine(AppDataFolder, "settings.json");
    private static readonly string HistoryPath = Path.Combine(AppDataFolder, "upload_history.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static AppSettings? _cachedSettings;
    private static List<UploadHistoryItem>? _cachedHistory;

    public static AppSettings Current => _cachedSettings ??= LoadSettings();
    public static IReadOnlyList<UploadHistoryItem> History => _cachedHistory ??= LoadHistory();

    public static void SaveSupabaseSettings(string projectUrl, string bucketName, string plainApiKey, string defaultLinkExpiry)
    {
        var settings = Current;
        settings.Supabase.ProjectUrl = projectUrl.Trim().TrimEnd('/');
        settings.Supabase.BucketName = bucketName.Trim();
        settings.Supabase.DefaultLinkExpiry = defaultLinkExpiry;

        if (!string.IsNullOrEmpty(plainApiKey))
        {
            settings.Supabase.EncryptedApiKey = EncryptWithDpapi(plainApiKey.Trim());
        }

        Directory.CreateDirectory(AppDataFolder);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions), Encoding.UTF8);
    }

    public static string GetDecryptedApiKey()
    {
        var encrypted = Current.Supabase.EncryptedApiKey;
        if (string.IsNullOrWhiteSpace(encrypted))
        {
            return string.Empty;
        }

        try
        {
            var encryptedBytes = Convert.FromBase64String(encrypted);
            var plainBytes = ProtectedData.Unprotect(encryptedBytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return string.Empty;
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
        var protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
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
        Directory.CreateDirectory(AppDataFolder);
        File.WriteAllText(HistoryPath, JsonSerializer.Serialize(history, JsonOptions), Encoding.UTF8);
    }
}
