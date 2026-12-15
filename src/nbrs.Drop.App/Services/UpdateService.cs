using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace nbrs.Drop.App.Services;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Unavailable
}

public sealed record ReleaseUpdateInfo(
    string TagName,
    string VersionDisplay,
    string ReleaseNotes,
    string HtmlUrl,
    string? PortableZipDownloadUrl,
    string? PortableZipFileName,
    long PortableZipSizeBytes);

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string CurrentVersionDisplay,
    ReleaseUpdateInfo? Release = null,
    string? StatusMessage = null);

public sealed record UpdateDownloadProgress(
    double Percentage,
    long BytesReceived,
    long? TotalBytes);

/// <summary>
/// Checks GitHub Releases for newer versions of nbrs.Drop and orchestrates safe self-updating via %TEMP%.
/// </summary>
public static class UpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/taalkhalaf/nbrs.Drop/releases/latest";
    public const string ReleasesLatestHtmlUrl = "https://github.com/taalkhalaf/nbrs.Drop/releases/latest";

    private static readonly HttpClient ApiHttp = CreateHttpClient(TimeSpan.FromSeconds(15));
    private static readonly HttpClient DownloadHttp = CreateHttpClient(TimeSpan.FromMinutes(10));

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        })
        {
            Timeout = timeout
        };

        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "nbrs.Drop");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var asmVersion = typeof(UpdateService).Assembly.GetName().Version;
        return NormalizeVersion(asmVersion ?? new Version(1, 0, 0, 0));
    }

    public static string GetCurrentVersionDisplay() => FormatVersionDisplay(GetCurrentVersion());

    public static Version NormalizeVersion(Version version) =>
        new(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));

    public static string FormatVersionDisplay(Version version)
    {
        var norm = NormalizeVersion(version);
        return norm.Revision > 0
            ? $"{norm.Major}.{norm.Minor}.{norm.Build}.{norm.Revision}"
            : $"{norm.Major}.{norm.Minor}.{norm.Build}";
    }

    public static bool TryParseTagVersion(string? rawTag, out Version normalizedVersion)
    {
        normalizedVersion = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return false;
        }

        var cleaned = rawTag.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V'))
        {
            cleaned = cleaned[1..].Trim();
        }

        var suffixIdx = cleaned.IndexOfAny(new[] { '-', '+' });
        if (suffixIdx > 0)
        {
            cleaned = cleaned[..suffixIdx];
        }

        var dotCount = cleaned.Count(c => c == '.');
        if (dotCount == 0 && int.TryParse(cleaned, out _))
        {
            cleaned += ".0.0";
        }
        else if (dotCount == 1)
        {
            cleaned += ".0";
        }

        if (!Version.TryParse(cleaned, out var parsed))
        {
            return false;
        }

        normalizedVersion = NormalizeVersion(parsed);
        return true;
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        var currentVersion = GetCurrentVersion();
        var currentDisplay = FormatVersionDisplay(currentVersion);

        try
        {
            using var response = await ApiHttp.GetAsync(LatestReleaseApiUrl, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    currentDisplay,
                    StatusMessage: $"أنت على أحدث إصدار (v{currentDisplay}).");
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.Unavailable,
                    currentDisplay,
                    StatusMessage: "تم الوصول إلى الحد المؤقت لطلبات GitHub API، يرجى المحاولة لاحقاً.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.Unavailable,
                    currentDisplay,
                    StatusMessage: $"تعذر التحقق من التحديثات حالياً (رمز {(int)response.StatusCode}).");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagProp)
                ? tagProp.GetString() ?? string.Empty
                : string.Empty;

            if (!TryParseTagVersion(tagName, out var remoteVersion))
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.Unavailable,
                    currentDisplay,
                    StatusMessage: "تعذر قراءة رقم الإصدار المنشور على GitHub.");
            }

            if (remoteVersion <= currentVersion)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    currentDisplay,
                    StatusMessage: $"أنت على أحدث إصدار (v{currentDisplay}).");
            }

            var htmlUrl = root.TryGetProperty("html_url", out var urlProp)
                ? urlProp.GetString()
                : null;
            if (!IsTrustedGitHubUrl(htmlUrl))
            {
                htmlUrl = ReleasesLatestHtmlUrl;
            }

            var body = root.TryGetProperty("body", out var bodyProp)
                ? (bodyProp.GetString() ?? string.Empty).Trim()
                : string.Empty;
            if (string.IsNullOrWhiteSpace(body))
            {
                body = "تحسينات جديدة في الأداء والاستقرار.";
            }

            string? zipUrl = null;
            string? zipName = null;
            long zipSize = 0;

            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? string.Empty : string.Empty;
                    var dlUrl = asset.TryGetProperty("browser_download_url", out var dProp) ? dProp.GetString() : null;
                    var size = asset.TryGetProperty("size", out var sProp) && sProp.TryGetInt64(out var sz) ? sz : 0L;

                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !IsTrustedGitHubUrl(dlUrl))
                    {
                        continue;
                    }

                    // Prefer win-x64 portable archive if multiple zip assets exist
                    if (zipUrl is null || name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                    {
                        zipUrl = dlUrl;
                        zipName = name;
                        zipSize = size;
                        if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                        {
                            break;
                        }
                    }
                }
            }

            var remoteDisplay = FormatVersionDisplay(remoteVersion);
            var info = new ReleaseUpdateInfo(
                tagName,
                remoteDisplay,
                body,
                htmlUrl!,
                zipUrl,
                zipName,
                zipSize);

            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                currentDisplay,
                Release: info,
                StatusMessage: $"يتوفر إصدار جديد (v{remoteDisplay}).");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Unavailable,
                currentDisplay,
                StatusMessage: "تعذر الاتصال بـ GitHub للتحقق من التحديثات (تحقق من الاتصال بالإنترنت).");
        }
    }

    public static async Task DownloadAndLaunchUpdaterAsync(
        ReleaseUpdateInfo release,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(release.PortableZipDownloadUrl) || !IsTrustedGitHubUrl(release.PortableZipDownloadUrl))
        {
            throw new InvalidOperationException("لا يتوفر ملف ZIP محمول مرفق بهذا الإصدار؛ يمكنك فتح صفحة GitHub للتحميل اليدوي.");
        }

        var appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var appExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(appExe) || !File.Exists(appExe))
        {
            appExe = Path.Combine(appDir, "nbrs.Drop.App.exe");
        }

        if (!File.Exists(appExe))
        {
            throw new FileNotFoundException("تعذر تحديد مسار ملف تشغيل التطبيق الحالي للتحديث التلقائي.", appExe);
        }

        var workDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop", "updates", $"upd_{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        var zipPath = Path.Combine(workDir, "nbrs.Drop-update.zip");
        var scriptPath = Path.Combine(workDir, "apply-update.ps1");

        try
        {
            using (var resp = await DownloadHttp.GetAsync(
                       release.PortableZipDownloadUrl,
                       HttpCompletionOption.ResponseHeadersRead,
                       cancellationToken))
            {
                if (!resp.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"فشل تحميل ملف التحديث (رمز {(int)resp.StatusCode}).");
                }

                var totalBytes = resp.Content.Headers.ContentLength
                    ?? (release.PortableZipSizeBytes > 0 ? release.PortableZipSizeBytes : null);

                await using var netStream = await resp.Content.ReadAsStreamAsync(cancellationToken);
                await using var fileStream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);

                var buffer = new byte[65536];
                long received = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;

                    var pct = totalBytes is > 0
                        ? Math.Clamp((double)received / totalBytes.Value * 100.0, 0.0, 100.0)
                        : 0.0;
                    progress?.Report(new UpdateDownloadProgress(pct, received, totalBytes));
                }
            }

            ValidateDownloadedZip(zipPath);
            progress?.Report(new UpdateDownloadProgress(100.0, new FileInfo(zipPath).Length, new FileInfo(zipPath).Length));

            var psScript = BuildUpdaterPowerShellScript();
            await File.WriteAllTextAsync(scriptPath, psScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken);

            // Shut down the shared background worker before spawning the updater
            await WorkerHostService.ShutdownIdleAsync(force: true);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"& '{scriptPath.Replace("'", "''")}'; Remove-Item -LiteralPath $env:NBRS_UPD_WORK_DIR -Recurse -Force -ErrorAction SilentlyContinue\"",
                WorkingDirectory = Path.GetTempPath(),
                UseShellExecute = false,
                CreateNoWindow = true
            };

            psi.Environment["NBRS_UPD_PID"] = Environment.ProcessId.ToString();
            psi.Environment["NBRS_UPD_APP_DIR"] = appDir;
            psi.Environment["NBRS_UPD_APP_EXE"] = appExe;
            psi.Environment["NBRS_UPD_ZIP"] = zipPath;
            psi.Environment["NBRS_UPD_WORK_DIR"] = workDir;

            _ = Process.Start(psi)
                ?? throw new InvalidOperationException("تعذر تشغيل سكربت تثبيت التحديث.");
        }
        catch
        {
            try
            {
                if (Directory.Exists(workDir))
                {
                    Directory.Delete(workDir, recursive: true);
                }
            }
            catch
            {
                // Ignore temp cleanup error
            }

            throw;
        }
    }

    private static void ValidateDownloadedZip(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count == 0)
        {
            throw new InvalidDataException("ملف التحديث المحمّل فارغ أو تالف.");
        }

        var dummyRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "nbrs_zip_check"));
        var dummyPrefix = dummyRoot + Path.DirectorySeparatorChar;
        var hasAppExe = false;

        foreach (var entry in archive.Entries)
        {
            var destPath = Path.GetFullPath(Path.Combine(dummyRoot, entry.FullName));
            if (!destPath.StartsWith(dummyPrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(destPath, dummyRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("يحتوي أرشيف التحديث على مسارات غير آمنة.");
            }

            if (string.Equals(entry.Name, "nbrs.Drop.App.exe", StringComparison.OrdinalIgnoreCase))
            {
               hasAppExe = true;
            }
        }

        if (!hasAppExe)
        {
            throw new InvalidDataException("ملف التحديث المحمّل لا يحتوي على nbrs.Drop.App.exe.");
        }
    }

    private static string BuildUpdaterPowerShellScript() =>
        """
        $ErrorActionPreference = "Stop"
        Add-Type -AssemblyName System.IO.Compression.FileSystem

        $targetPid = [int]$env:NBRS_UPD_PID
        $appDir    = $env:NBRS_UPD_APP_DIR
        $appExe    = $env:NBRS_UPD_APP_EXE
        $zipPath   = $env:NBRS_UPD_ZIP
        $workDir   = $env:NBRS_UPD_WORK_DIR

        for ($i = 0; $i -lt 50; $i++) {
            $running = @()
            try {
                $p = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
                if ($p) { $running += $p }
            } catch {}

            foreach ($name in @("nbrs.Drop.App", "nbrs.Drop.Worker")) {
                $procs = Get-Process -Name $name -ErrorAction SilentlyContinue
                foreach ($pr in $procs) {
                    try {
                        if ($pr.MainModule -and $pr.MainModule.FileName -and
                            $pr.MainModule.FileName.StartsWith($appDir, [System.StringComparison]::OrdinalIgnoreCase)) {
                            $running += $pr
                        }
                    } catch {}
                }
            }

            if ($running.Count -eq 0) { break }
            if ($i -ge 20) {
                foreach ($pr in $running) {
                    try { Stop-Process -Id $pr.Id -Force -ErrorAction SilentlyContinue } catch {}
                }
            }
            Start-Sleep -Milliseconds 300
        }

        Start-Sleep -Milliseconds 300

        $extractDir = Join-Path $workDir "payload"
        if (Test-Path -LiteralPath $extractDir) {
            Remove-Item -LiteralPath $extractDir -Recurse -Force
        }
        [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $extractDir)

        $sourceRoot = $extractDir
        if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot "nbrs.Drop.App.exe"))) {
            $subDirs = @(Get-ChildItem -LiteralPath $extractDir -Directory)
            if ($subDirs.Count -eq 1 -and (Test-Path -LiteralPath (Join-Path $subDirs[0].FullName "nbrs.Drop.App.exe"))) {
                $sourceRoot = $subDirs[0].FullName
            }
        }

        if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot "nbrs.Drop.App.exe"))) {
            throw "nbrs.Drop.App.exe was not found in extracted update archive."
        }

        New-Item -ItemType Directory -Force -Path $appDir | Out-Null
        $copied = $false
        for ($attempt = 1; $attempt -le 6; $attempt++) {
            try {
                Get-ChildItem -LiteralPath $sourceRoot -Force | ForEach-Object {
                    Copy-Item -LiteralPath $_.FullName -Destination $appDir -Recurse -Force
                }
                $copied = $true
                break
            } catch {
                if ($attempt -eq 6) { throw }
                Start-Sleep -Milliseconds 500
            }
        }

        Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $extractDir -Recurse -Force -ErrorAction SilentlyContinue

        if ($copied -and (Test-Path -LiteralPath $appExe)) {
            Start-Process -FilePath $appExe -WorkingDirectory $appDir
        }
        """;

    public static bool IsTrustedGitHubUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var host = uri.Host;
        return string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(host, "api.github.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }
}
