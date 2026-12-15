using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace nbrs.Drop.App.Services;

/// <summary>
/// Thrown when an object was uploaded and persisted to upload_history.json,
/// but generating its post-upload signed URL failed.
/// </summary>
public sealed class SupabaseLinkGenerationException : InvalidOperationException
{
    public UploadHistoryItem UploadedItem { get; }

    public SupabaseLinkGenerationException(string message, UploadHistoryItem uploadedItem, Exception? innerException = null)
        : base(message, innerException)
    {
        UploadedItem = uploadedItem;
    }
}

/// <summary>
/// Lightweight HttpClient wrapper for Supabase Storage REST API (Upload, Signed URL, Test, Delete).
/// </summary>
public static class SupabaseStorageService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    })
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    public static async Task TestConnectionAsync(
        string projectUrl,
        string bucketName,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectUrl) || string.IsNullOrWhiteSpace(bucketName) || string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("يرجى تعبئة جميع الحقول المطلوبة.");
        }

        var baseUrl = SettingsService.NormalizeProjectUrl(projectUrl, validateHttps: true);
        var bucket = bucketName.Trim();

        var endpoint = $"{baseUrl}/storage/v1/object/list/{Uri.EscapeDataString(bucket)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        AddAuthHeaders(request, apiKey.Trim());
        request.Content = new StringContent("{\"prefix\":\"\",\"limit\":1}", Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"فشل الاتصال ({(int)response.StatusCode}): {body}");
        }
    }

    public static async Task<UploadHistoryItem> UploadFileAsync(string localFilePath, CancellationToken cancellationToken = default)
    {
        var supa = SettingsService.Current.Supabase;
        var baseUrl = SettingsService.NormalizeProjectUrl(supa.ProjectUrl, validateHttps: !string.IsNullOrWhiteSpace(supa.ProjectUrl));
        var apiKey = SettingsService.GetDecryptedApiKey(baseUrl);

        if (!supa.IsConfigured || string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException("يرجى ضبط إعدادات Supabase Storage ومفتاح المشروع الحالي أولاً.");
        }

        if (!File.Exists(localFilePath))
        {
            throw new FileNotFoundException("الملف غير موجود.", localFilePath);
        }

        var bucket = supa.BucketName.Trim();
        var fileName = Path.GetFileName(localFilePath);
        var ext = Path.GetExtension(fileName);
        var safeExt = new string(ext.Where(c => char.IsAsciiLetterOrDigit(c) || c == '.').ToArray());
        var objectPath = $"uploads/{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}{safeExt}";
        var escapedObjectPath = string.Join("/", objectPath.Split('/').Select(Uri.EscapeDataString));

        var uploadUrl = $"{baseUrl}/storage/v1/object/{Uri.EscapeDataString(bucket)}/{escapedObjectPath}";
        using var uploadReq = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
        AddAuthHeaders(uploadReq, apiKey);
        uploadReq.Headers.Add("x-upsert", "true");

        await using (var fs = File.OpenRead(localFilePath))
        {
            using var streamContent = new StreamContent(fs);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue(GetMimeType(Path.GetExtension(fileName)));
            uploadReq.Content = streamContent;

            using var uploadResp = await Http.SendAsync(uploadReq, cancellationToken);
            if (!uploadResp.IsSuccessStatusCode)
            {
                var errBody = await uploadResp.Content.ReadAsStringAsync(cancellationToken);
                throw new InvalidOperationException($"فشل الرفع ({(int)uploadResp.StatusCode}): {errBody}");
            }
        }

        // Persist upload record immediately upon successful cloud upload (before URL signing or clipboard copy)
        var isPublic = string.Equals(supa.DefaultLinkExpiry, "Public", StringComparison.OrdinalIgnoreCase);
        var historyItem = new UploadHistoryItem
        {
            FileName = fileName,
            ObjectPath = objectPath,
            ProjectUrl = baseUrl,
            BucketName = bucket,
            ShareUrl = isPublic
                ? $"{baseUrl}/storage/v1/object/public/{Uri.EscapeDataString(bucket)}/{escapedObjectPath}"
                : string.Empty,
            UploadedAt = DateTime.Now,
            ExpiryLabel = isPublic ? "رابط عام دائم" : "تم الرفع (بانتظار الرابط المؤقت)"
        };

        SettingsService.AddUploadHistory(historyItem);

        if (!isPublic)
        {
            try
            {
                var (expiresIn, expiryLabel) = string.Equals(supa.DefaultLinkExpiry, "7d", StringComparison.OrdinalIgnoreCase)
                    ? (604800, "صالح 7 أيام")
                    : (86400, "صالح 24 ساعة");

                var signedUrl = await CreateSignedUrlAsync(baseUrl, bucket, escapedObjectPath, apiKey, expiresIn, cancellationToken);
                historyItem.ShareUrl = signedUrl;
                historyItem.ExpiryLabel = expiryLabel;
                SettingsService.UpdateUploadHistory(historyItem);
            }
            catch (Exception ex)
            {
                historyItem.ExpiryLabel = "تم الرفع (تعذر توليد الرابط المؤقت)";
                SettingsService.UpdateUploadHistory(historyItem);
                throw new SupabaseLinkGenerationException(
                    $"تم رفع الملف وتسجيله في السجل، لكن تعذر إنشاء الرابط المؤقت: {ex.Message}",
                    historyItem,
                    ex);
            }
        }

        return historyItem;
    }

    public static Task DeleteFileAsync(UploadHistoryItem item, CancellationToken cancellationToken = default) =>
        DeleteFileAsync(item.ObjectPath, item.ProjectUrl, item.BucketName, cancellationToken);

    public static async Task DeleteFileAsync(
        string objectPath,
        string? projectUrl = null,
        string? bucketName = null,
        CancellationToken cancellationToken = default)
    {
        var supa = SettingsService.Current.Supabase;
        var rawTargetUrl = !string.IsNullOrWhiteSpace(projectUrl) ? projectUrl : supa.ProjectUrl;
        var targetUrl = SettingsService.NormalizeProjectUrl(rawTargetUrl, validateHttps: !string.IsNullOrWhiteSpace(rawTargetUrl));
        var targetBucket = (!string.IsNullOrWhiteSpace(bucketName) ? bucketName : supa.BucketName).Trim();

        if (string.IsNullOrWhiteSpace(targetUrl) || string.IsNullOrWhiteSpace(targetBucket))
        {
            throw new InvalidOperationException("بيانات مشروع أو حاوية Supabase غير مكتملة لحذف الملف.");
        }

        var apiKey = SettingsService.GetDecryptedApiKey(targetUrl);
        if (string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException(
                $"هذا الملف مرتبط بالمشروع ({targetUrl}) ولا يتطابق مع مفتاح المشروع المحفوظ حالياً. لحذفه من السحابة، يرجى ضبط مفتاح ذلك المشروع أولاً.");
        }

        var deleteUrl = $"{targetUrl}/storage/v1/object/{Uri.EscapeDataString(targetBucket)}";

        using var req = new HttpRequestMessage(HttpMethod.Delete, deleteUrl);
        AddAuthHeaders(req, apiKey);
        var payload = JsonSerializer.Serialize(new { prefixes = new[] { objectPath } });
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            var errBody = await resp.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"فشل الحذف ({(int)resp.StatusCode}): {errBody}");
        }
    }

    private static async Task<string> CreateSignedUrlAsync(
        string baseUrl,
        string bucket,
        string escapedObjectPath,
        string apiKey,
        int expiresInSeconds,
        CancellationToken cancellationToken)
    {
        var signUrl = $"{baseUrl}/storage/v1/object/sign/{Uri.EscapeDataString(bucket)}/{escapedObjectPath}";
        using var req = new HttpRequestMessage(HttpMethod.Post, signUrl);
        AddAuthHeaders(req, apiKey);
        req.Content = new StringContent($"{{\"expiresIn\":{expiresInSeconds}}}", Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"فشل إنشاء الرابط المؤقت ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("signedURL", out var prop))
        {
            var signedPath = prop.GetString() ?? string.Empty;
            return signedPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? signedPath
                : $"{baseUrl}/storage/v1{signedPath}";
        }

        throw new InvalidOperationException("لم يُرجع الخادم رابطاً مؤقتاً صالحاً.");
    }

    private static void AddAuthHeaders(HttpRequestMessage req, string apiKey)
    {
        req.Headers.Add("apikey", apiKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
    }

    private static string GetMimeType(string ext) => ext.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".gif" => "image/gif",
        ".ico" => "image/x-icon",
        ".zip" => "application/zip",
        _ => "application/octet-stream"
    };
}
