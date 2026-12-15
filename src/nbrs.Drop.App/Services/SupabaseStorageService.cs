using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace nbrs.Drop.App.Services;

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
        var baseUrl = projectUrl.Trim().TrimEnd('/');
        var bucket = bucketName.Trim();
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("يرجى تعبئة جميع الحقول المطلوبة.");
        }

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
        var apiKey = SettingsService.GetDecryptedApiKey();

        if (!supa.IsConfigured || string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException("يرجى ضبط إعدادات Supabase Storage أولاً.");
        }

        if (!File.Exists(localFilePath))
        {
            throw new FileNotFoundException("الملف غير موجود.", localFilePath);
        }

        var baseUrl = supa.ProjectUrl.TrimEnd('/');
        var bucket = supa.BucketName;
        var fileName = Path.GetFileName(localFilePath);
        var ext = Path.GetExtension(fileName);
        var safeExt = new string(ext.Where(c => char.IsAsciiLetterOrDigit(c) || c == '.').ToArray());
        var objectPath = $"uploads/{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}{safeExt}";
        var escapedObjectPath = string.Join("/", objectPath.Split('/').Select(Uri.EscapeDataString));

        var uploadUrl = $"{baseUrl}/storage/v1/object/{Uri.EscapeDataString(bucket)}/{escapedObjectPath}";
        using var uploadReq = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
        AddAuthHeaders(uploadReq, apiKey);
        uploadReq.Headers.Add("x-upsert", "true");

        await using var fs = File.OpenRead(localFilePath);
        using var streamContent = new StreamContent(fs);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue(GetMimeType(Path.GetExtension(fileName)));
        uploadReq.Content = streamContent;

        using var uploadResp = await Http.SendAsync(uploadReq, cancellationToken);
        if (!uploadResp.IsSuccessStatusCode)
        {
            var errBody = await uploadResp.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"فشل الرفع ({(int)uploadResp.StatusCode}): {errBody}");
        }

        var (shareUrl, expiryLabel) = supa.DefaultLinkExpiry switch
        {
            "24h" => (await CreateSignedUrlAsync(baseUrl, bucket, escapedObjectPath, apiKey, 86400, cancellationToken), "صالح 24 ساعة"),
            "7d" => (await CreateSignedUrlAsync(baseUrl, bucket, escapedObjectPath, apiKey, 604800, cancellationToken), "صالح 7 أيام"),
            _ => ($"{baseUrl}/storage/v1/object/public/{Uri.EscapeDataString(bucket)}/{escapedObjectPath}", "رابط عام دائم")
        };

        var historyItem = new UploadHistoryItem
        {
            FileName = fileName,
            ObjectPath = objectPath,
            ShareUrl = shareUrl,
            UploadedAt = DateTime.Now,
            ExpiryLabel = expiryLabel
        };

        SettingsService.AddUploadHistory(historyItem);
        return historyItem;
    }

    public static async Task DeleteFileAsync(string objectPath, CancellationToken cancellationToken = default)
    {
        var supa = SettingsService.Current.Supabase;
        var apiKey = SettingsService.GetDecryptedApiKey();
        if (!supa.IsConfigured || string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException("إعدادات Supabase غير مكتملة.");
        }

        var baseUrl = supa.ProjectUrl.TrimEnd('/');
        var deleteUrl = $"{baseUrl}/storage/v1/object/{Uri.EscapeDataString(supa.BucketName)}";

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
        ".zip" => "application/zip",
        _ => "application/octet-stream"
    };
}
