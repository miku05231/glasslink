using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GlassLink.Services;

public sealed class AppUpdateException : Exception
{
    public AppUpdateException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

public sealed record UpdateAsset(string Name, string DownloadUrl, long Size, string? Sha256Digest);

public sealed record UpdateInfo(Version Version, string TagName, string DisplayVersion, UpdateAsset Asset);

public readonly record struct UpdateDownloadProgress(double? Percent, long Bytes, long? Total);

public static class AppUpdater
{
    public const string DefaultFeedUrl = "https://api.github.com/repos/miku05231/glasslink/releases/latest";
    public const string UpdateFeedEnvVar = "GLASSLINK_UPDATE_FEED";
    private const string SetupAssetPrefix = "GlassLinkSetup-";
    private const string SetupAssetSuffix = ".exe";
    private const string HelperScriptFileName = "glasslink-update.ps1";
    private const string HelperLogFileName = "update.log";

    private static readonly Lazy<Version> LazyCurrentVersion = new(LoadCurrentVersion);

    public static Version CurrentVersion => LazyCurrentVersion.Value;

    public static string CurrentVersionText => FormatVersion(CurrentVersion);

    public static string FeedUrl
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable(UpdateFeedEnvVar);
            return string.IsNullOrWhiteSpace(custom) ? DefaultFeedUrl : custom.Trim();
        }
    }

    public static string UpdateDirectory => Path.Combine(Path.GetTempPath(), "GlassLinkUpdate");

    public static string HelperScriptPath => Path.Combine(UpdateDirectory, HelperScriptFileName);

    public static string HelperLogPath => Path.Combine(UpdateDirectory, HelperLogFileName);

    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            value = value[1..];
        }

        var cut = value.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0)
        {
            value = value[..cut];
        }

        var parts = value.Split('.');
        if (parts.Length < 2 || parts.Length > 4)
        {
            return false;
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 0)
            {
                return false;
            }

            numbers[i] = n;
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    public static Version NormalizeVersion(Version version)
    {
        return new Version(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));
    }

    public static string FormatVersion(Version version)
    {
        var normalized = NormalizeVersion(version);
        return normalized.Revision > 0
            ? $"{normalized.Major}.{normalized.Minor}.{normalized.Build}.{normalized.Revision}"
            : $"{normalized.Major}.{normalized.Minor}.{normalized.Build}";
    }

    public static bool IsNewer(Version latest, Version current)
    {
        return NormalizeVersion(latest).CompareTo(NormalizeVersion(current)) > 0;
    }

    public static async Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        using var client = CreateClient(TimeSpan.FromSeconds(20));
        return await CheckForUpdateAsync(client, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<UpdateInfo?> CheckForUpdateAsync(HttpClient client, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, FeedUrl);
        ApplyCommonHeaders(request, acceptJson: true);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AppUpdateException("连接 GitHub 超时，请检查网络后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new AppUpdateException("无法连接 GitHub，请检查网络后重试。", ex);
        }
        catch (Exception ex) when (ex is not AppUpdateException)
        {
            throw new AppUpdateException("检查更新失败，请稍后重试。", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new AppUpdateException(DescribeHttpError(response, "检查更新"));
            }

            string json;
            try
            {
                json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new AppUpdateException("读取 GitHub 更新信息超时，请检查网络后重试。");
            }
            catch (Exception ex) when (ex is not AppUpdateException)
            {
                throw new AppUpdateException("读取 GitHub 更新信息失败，请检查网络后重试。", ex);
            }

            return ParseRelease(json);
        }
    }

    public static UpdateInfo? ParseRelease(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new AppUpdateException("GitHub 返回的更新信息格式无法识别。", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new AppUpdateException("GitHub 返回的更新信息格式无法识别。");
            }

            var tag = GetString(root, "tag_name")?.Trim() ?? string.Empty;
            if (!TryParseVersion(tag, out var latestVersion))
            {
                throw new AppUpdateException($"无法识别最新版本号「{tag}」。");
            }

            if (!IsNewer(latestVersion, CurrentVersion))
            {
                return null;
            }

            UpdateAsset? asset = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in assets.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var name = GetString(item, "name");
                    if (string.IsNullOrEmpty(name) ||
                        !name.StartsWith(SetupAssetPrefix, StringComparison.OrdinalIgnoreCase) ||
                        !name.EndsWith(SetupAssetSuffix, StringComparison.OrdinalIgnoreCase) ||
                        name.Contains('/') || name.Contains('\\'))
                    {
                        continue;
                    }

                    var url = GetString(item, "browser_download_url");
                    if (string.IsNullOrWhiteSpace(url) ||
                        !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                    {
                        continue;
                    }

                    long size = 0;
                    if (item.TryGetProperty("size", out var sizeElement) &&
                        sizeElement.ValueKind == JsonValueKind.Number &&
                        sizeElement.TryGetInt64(out var parsedSize))
                    {
                        size = parsedSize;
                    }

                    var digest = GetString(item, "digest");
                    asset = new UpdateAsset(name, uri.AbsoluteUri, size, string.IsNullOrWhiteSpace(digest) ? null : digest.Trim());
                    break;
                }
            }

            if (asset == null)
            {
                throw new AppUpdateException($"新版本 v{FormatVersion(latestVersion)} 的发布里没有找到 Windows 安装包（GlassLinkSetup-*.exe）。");
            }

            return new UpdateInfo(latestVersion, tag, "v" + FormatVersion(latestVersion), asset);
        }
    }

    public static async Task<string> DownloadAssetAsync(
        UpdateInfo update,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var client = CreateClient(TimeSpan.FromMinutes(30));
        return await DownloadAssetAsync(client, update, progress, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string> DownloadAssetAsync(
        HttpClient client,
        UpdateInfo update,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(UpdateDirectory);
        var fileName = SetupAssetPrefix + SanitizeTag(update.TagName) + SetupAssetSuffix;
        var targetPath = Path.Combine(UpdateDirectory, fileName);

        try
        {
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AppUpdateException("无法清理旧的安装包文件：" + ex.Message, ex);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, update.Asset.DownloadUrl);
        ApplyCommonHeaders(request, acceptJson: false);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AppUpdateException("下载安装包超时，请检查网络后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new AppUpdateException("下载安装包失败，请检查网络后重试。", ex);
        }
        catch (Exception ex) when (ex is not AppUpdateException)
        {
            throw new AppUpdateException("下载安装包失败，请稍后重试。", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new AppUpdateException(DescribeHttpError(response, "下载安装包"));
            }

            var contentLength = response.Content.Headers.ContentLength;
            long? total = contentLength is > 0
                ? contentLength
                : (update.Asset.Size > 0 ? update.Asset.Size : null);
            long downloaded = 0;
            var lastPercent = -1;

            try
            {
                await using (var networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var fileStream = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    progress?.Report(new UpdateDownloadProgress(total is > 0 ? 0 : null, 0, total));
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await networkStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        downloaded += read;

                        double? percent = total is > 0
                            ? Math.Min(100.0, downloaded * 100.0 / total.Value)
                            : null;
                        var percentInt = percent is double value ? (int)value : -1;
                        if (percentInt != lastPercent || total is not > 0)
                        {
                            lastPercent = percentInt;
                            progress?.Report(new UpdateDownloadProgress(percent, downloaded, total));
                        }
                    }

                    await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                progress?.Report(new UpdateDownloadProgress(100, downloaded, total));

                if (!string.IsNullOrWhiteSpace(update.Asset.Sha256Digest))
                {
                    var expectedHash = ParseSha256Digest(update.Asset.Sha256Digest);
                    string actualHash;
                    await using (var fileStream = File.OpenRead(targetPath))
                    {
                        var hash = await SHA256.HashDataAsync(fileStream, cancellationToken).ConfigureAwait(false);
                        actualHash = Convert.ToHexString(hash);
                    }

                    if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new AppUpdateException("下载的安装包校验失败（SHA-256 不匹配），已删除损坏文件，请重试。");
                    }
                }
                else if (total is long expectedLength && downloaded != expectedLength)
                {
                    throw new AppUpdateException($"下载的安装包大小不匹配（应为 {expectedLength} 字节，实际 {downloaded} 字节），已删除损坏文件，请重试。");
                }

                return targetPath;
            }
            catch (Exception ex)
            {
                TryDelete(targetPath);
                if (ex is AppUpdateException)
                {
                    throw;
                }

                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                if (ex is OperationCanceledException)
                {
                    throw new AppUpdateException("下载安装包超时，请检查网络后重试。", ex);
                }

                if (ex is IOException)
                {
                    throw new AppUpdateException("下载安装包中断（网络异常或无法写入临时目录），已删除未完成的文件，请检查网络后重试。", ex);
                }

                if (ex is UnauthorizedAccessException)
                {
                    throw new AppUpdateException("保存安装包失败（没有临时目录写入权限）：" + ex.Message, ex);
                }

                throw new AppUpdateException("下载安装包失败：" + ex.Message, ex);
            }
        }
    }

    public static void LaunchInstaller(string setupPath, int currentProcessId)
    {
        if (string.IsNullOrWhiteSpace(setupPath) || !File.Exists(setupPath))
        {
            throw new AppUpdateException("安装包文件不存在，无法开始安装。");
        }

        try
        {
            Directory.CreateDirectory(UpdateDirectory);
            File.WriteAllText(HelperScriptPath, HelperScript, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AppUpdateException("无法写入更新辅助脚本：" + ex.Message, ex);
        }

        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powershell))
        {
            powershell = "powershell.exe";
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = powershell,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = UpdateDirectory
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-WindowStyle");
        startInfo.ArgumentList.Add("Hidden");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(HelperScriptPath);
        startInfo.ArgumentList.Add("-ProcessId");
        startInfo.ArgumentList.Add(currentProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-SetupPath");
        startInfo.ArgumentList.Add(setupPath);
        startInfo.ArgumentList.Add("-LogPath");
        startInfo.ArgumentList.Add(HelperLogPath);

        try
        {
            var process = Process.Start(startInfo);
            if (process == null)
            {
                throw new AppUpdateException("无法启动更新辅助进程。");
            }
        }
        catch (AppUpdateException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AppUpdateException("无法启动更新辅助进程：" + ex.Message, ex);
        }
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };
        return new HttpClient(handler) { Timeout = timeout };
    }

    private static void ApplyCommonHeaders(HttpRequestMessage request, bool acceptJson)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", "GlassLink/" + CurrentVersionText);
        if (acceptJson)
        {
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
        }
    }

    private static string DescribeHttpError(HttpResponseMessage response, string action)
    {
        var code = (int)response.StatusCode;
        if (response.StatusCode == HttpStatusCode.Forbidden || code == 429)
        {
            var remaining = response.Headers.TryGetValues("x-ratelimit-remaining", out var remainingValues)
                ? remainingValues.FirstOrDefault()
                : null;
            if (code == 429 || remaining == "0")
            {
                var when = string.Empty;
                if (response.Headers.TryGetValues("x-ratelimit-reset", out var resetValues) &&
                    long.TryParse(resetValues.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch))
                {
                    try
                    {
                        var local = DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime();
                        when = $"，预计 {local:HH:mm} 恢复";
                    }
                    catch
                    {
                    }
                }

                return $"GitHub 接口请求过于频繁（限流），请稍后再试{when}。";
            }

            return "GitHub 拒绝了本次请求（HTTP 403），请稍后再试。";
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return "未找到 GitHub 发布信息（HTTP 404）。";
        }

        if (response.StatusCode == HttpStatusCode.BadGateway ||
            response.StatusCode == HttpStatusCode.ServiceUnavailable ||
            response.StatusCode == HttpStatusCode.GatewayTimeout)
        {
            return $"GitHub 服务暂时不可用（HTTP {code}），请稍后再试。";
        }

        return $"{action}请求失败（HTTP {code}）。";
    }

    private static string ParseSha256Digest(string digest)
    {
        const string prefix = "sha256:";
        var value = digest.Trim();
        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new AppUpdateException($"暂不支持的安装包校验方式「{digest}」。");
        }

        var hex = value[prefix.Length..].Trim();
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
        {
            throw new AppUpdateException("更新信息里的 SHA-256 校验值格式无效。");
        }

        return hex;
    }

    private static string SanitizeTag(string tag)
    {
        var builder = new StringBuilder();
        foreach (var ch in (tag ?? string.Empty).Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch == '.' || ch == '-' || ch == '_')
            {
                builder.Append(ch);
            }
        }

        return builder.Length > 0 ? builder.ToString() : FormatVersion(CurrentVersion);
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    private static Version LoadCurrentVersion()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                if (TryParseVersion(info.FileVersion, out var fileVersion))
                {
                    return fileVersion;
                }

                if (TryParseVersion(info.ProductVersion, out var productVersion))
                {
                    return productVersion;
                }
            }
        }
        catch
        {
        }

        try
        {
            var assemblyVersion = typeof(AppUpdater).Assembly.GetName().Version;
            if (assemblyVersion != null)
            {
                return NormalizeVersion(assemblyVersion);
            }
        }
        catch
        {
        }

        return new Version(0, 0, 0, 0);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private const string HelperScript = """
param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$SetupPath,
    [string]$RegistryPath = 'HKCU:\Software\GlassLink',
    [string]$FallbackDir = '',
    [string]$LogPath = ''
)

$ErrorActionPreference = 'Stop'

function Write-UpdateLog([string]$Message) {
    if ([string]::IsNullOrWhiteSpace($LogPath)) {
        return
    }
    try {
        $stamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        Add-Content -Path $LogPath -Value ("{0} {1}" -f $stamp, $Message) -Encoding UTF8
    } catch {
    }
}

try {
    Write-UpdateLog ("helper start pid={0} setup={1}" -f $ProcessId, $SetupPath)

    # Wait for the running GlassLink process to exit before replacing files.
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        $existing = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if (-not $existing) {
            break
        }
        Start-Sleep -Milliseconds 250
    }
    Write-UpdateLog "old process exited or wait timed out"

    # Run the NSIS installer silently. It reuses HKCU InstallDir when present.
    $install = Start-Process -FilePath $SetupPath -ArgumentList '/S' -PassThru -Wait -WindowStyle Hidden
    Write-UpdateLog ("installer exit code={0}" -f $install.ExitCode)
    if ($install.ExitCode -ne 0) {
        Write-UpdateLog "installer failed, skipping relaunch"
        exit 0
    }

    $installDir = $null
    try {
        if (Test-Path -LiteralPath $RegistryPath) {
            $props = Get-ItemProperty -LiteralPath $RegistryPath -ErrorAction SilentlyContinue
            if ($props -and $props.InstallDir) {
                $installDir = [string]$props.InstallDir
            }
        }
    } catch {
        Write-UpdateLog ("registry read failed: {0}" -f $_.Exception.Message)
    }

    if ([string]::IsNullOrWhiteSpace($installDir)) {
        if ([string]::IsNullOrWhiteSpace($FallbackDir)) {
            $FallbackDir = Join-Path $env:LOCALAPPDATA 'Programs\GlassLink'
        }
        $installDir = $FallbackDir
        Write-UpdateLog "InstallDir missing, using fallback"
    }

    $exePath = Join-Path $installDir 'GlassLink.App.exe'
    if (Test-Path -LiteralPath $exePath) {
        Write-UpdateLog ("relaunching {0}" -f $exePath)
        Start-Process -FilePath $exePath -WorkingDirectory $installDir
    } else {
        Write-UpdateLog ("target exe not found: {0}" -f $exePath)
    }
} catch {
    Write-UpdateLog ("helper error: {0}" -f $_.Exception.Message)
}
""";
}
