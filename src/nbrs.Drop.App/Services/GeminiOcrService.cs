using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace nbrs.Drop.App.Services;

/// <summary>
/// Optional high-accuracy OCR powered by the user's own Google Gemini API key (DPAPI-encrypted locally).
/// </summary>
public static class GeminiOcrService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    })
    {
        Timeout = TimeSpan.FromMinutes(2)
    };

    private const string OcrPrompt =
        "Extract ALL text from this image/document page verbatim. Preserve Arabic and English text, numbers, line breaks, and table structure accurately. Output ONLY the extracted text without any introduction, commentary, or markdown fences.";

    public static async Task TestConnectionAsync(string apiKey, string model, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("يرجى إدخال مفتاح Gemini API أولاً.");
        }

        var chosenModel = string.IsNullOrWhiteSpace(model) ? "gemini-2.5-flash" : model.Trim();
        var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(chosenModel)}:generateContent";

        var payload = new
        {
            contents = new[]
            {
                new
                {
                    parts = new object[] { new { text = "Reply with OK only." } }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
        req.Headers.Add("x-goog-api-key", apiKey.Trim());
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"فشل الاتصال بـ Gemini ({(int)resp.StatusCode}): {err}");
        }
    }

    public static async Task<string> RecognizeImageFileAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("الصورة غير موجودة.", imagePath);
        }

        var bytes = await File.ReadAllBytesAsync(imagePath, cancellationToken);
        var ext = Path.GetExtension(imagePath).ToLowerInvariant();
        var mime = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            _ => "image/jpeg"
        };

        return await RecognizeImageBytesAsync(bytes, mime, cancellationToken);
    }

    public static async Task<string> RecognizePdfAsync(
        string pdfPath,
        IProgress<(int Current, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(pdfPath))
        {
            throw new FileNotFoundException("ملف الـ PDF غير موجود.", pdfPath);
        }

        await using var worker = new PdfWorkerClient();
        worker.Start();
        var pageCount = await worker.OpenPdfAsync(pdfPath, cancellationToken);
        var sb = new StringBuilder();

        for (var i = 0; i < pageCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report((i + 1, pageCount));

            var jpgBytes = await worker.RenderThumbnailAsync(i, maxWidth: 1650, cancellationToken);
            var text = await RecognizeImageBytesAsync(jpgBytes, "image/jpeg", cancellationToken);

            if (pageCount > 1)
            {
                sb.AppendLine($"--- صفحة {i + 1} ---");
            }
            sb.AppendLine(string.IsNullOrWhiteSpace(text) ? "(لم يتم العثور على نص في هذه الصفحة)" : text);
            if (pageCount > 1)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().Trim();
    }

    public static async Task<string> RecognizeImageBytesAsync(
        byte[] imageBytes,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        var apiKey = SettingsService.GetDecryptedGeminiApiKey();
        if (string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException("لم يتم ربط مفتاح Gemini API في الإعدادات بعد.");
        }

        var model = string.IsNullOrWhiteSpace(SettingsService.Current.Gemini.Model)
            ? "gemini-2.5-flash"
            : SettingsService.Current.Gemini.Model;

        var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
        var payload = new
        {
            contents = new[]
            {
                new
                {
                    parts = new object[]
                    {
                        new { text = OcrPrompt },
                        new
                        {
                            inline_data = new
                            {
                                mime_type = mimeType,
                                data = Convert.ToBase64String(imageBytes)
                            }
                        }
                    }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
        req.Headers.Add("x-goog-api-key", apiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"فشل استخراج النص عبر Gemini ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
            candidates.GetArrayLength() > 0 &&
            candidates[0].TryGetProperty("content", out var content) &&
            content.TryGetProperty("parts", out var parts))
        {
            var sb = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textProp))
                {
                    sb.AppendLine(textProp.GetString());
                }
            }
            return sb.ToString().Trim();
        }

        return string.Empty;
    }
}
