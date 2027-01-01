using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace DOpusWhisper.Core.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string TagName,
    string ReleaseName,
    string ReleaseUrl,
    string DownloadUrl,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt);

public sealed class GitHubUpdateService
{
    public const string Owner = "HedleyLamaar";
    public const string Repo = "DOpus-Transcribe";
    public const string AuthorName = "Berkeley Goodloe";
    public const string GitHubProfileUrl = "https://github.com/HedleyLamaar";
    public const string GitHubRepoUrl = "https://github.com/HedleyLamaar/DOpus-Transcribe";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/HedleyLamaar/DOpus-Transcribe/releases/latest";
    public const string FallbackDownloadUrl = "https://github.com/HedleyLamaar/DOpus-Transcribe/releases/latest/download/DOpusWhisper-win-x64.zip";
    public const string AssetFileName = "DOpusWhisper-win-x64.zip";
    public const string LicenseSummary = "Free to use without modification.";

    private readonly HttpClient _http;

    public GitHubUpdateService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    }

    public static string GetCurrentVersionString(Assembly? assembly = null)
    {
        var asm = assembly ?? Assembly.GetEntryAssembly() ?? typeof(GitHubUpdateService).Assembly;
        var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            var plusIdx = infoVer.IndexOf('+');
            if (plusIdx >= 0) infoVer = infoVer[..plusIdx];
            var trimmed = infoVer.Trim().TrimStart('v', 'V');
            if (!string.IsNullOrWhiteSpace(trimmed)) return trimmed;
        }

        return asm.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var cleaned = raw.Trim().TrimStart('v', 'V');
        var sepIdx = cleaned.IndexOfAny(['-', '+']);
        if (sepIdx >= 0) cleaned = cleaned[..sepIdx];

        if (!Version.TryParse(cleaned, out var parsed)) return false;

        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    public static bool IsNewerVersion(string currentVersion, string latestTag)
    {
        if (TryParseVersion(currentVersion, out var current) && TryParseVersion(latestTag, out var latest))
        {
            return latest > current;
        }

        if (string.IsNullOrWhiteSpace(latestTag)) return false;

        var normCurrent = currentVersion.Trim().TrimStart('v', 'V');
        var normLatest = latestTag.Trim().TrimStart('v', 'V');
        return !string.Equals(normCurrent, normLatest, StringComparison.OrdinalIgnoreCase);
    }

    public static UpdateCheckResult ParseLatestReleaseJson(string json, string currentVersion)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tagName = GetStringProperty(root, "tag_name");
        var releaseName = GetStringProperty(root, "name");
        var releaseUrl = GetStringProperty(root, "html_url");
        var releaseNotes = GetStringProperty(root, "body");
        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubProp) &&
            pubProp.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(pubProp.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        var downloadUrl = FallbackDownloadUrl;
        if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsProp.EnumerateArray())
            {
                var name = GetStringProperty(asset, "name");
                if (string.Equals(name, AssetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    var assetUrl = GetStringProperty(asset, "browser_download_url");
                    if (!string.IsNullOrWhiteSpace(assetUrl))
                    {
                        downloadUrl = assetUrl;
                    }
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(releaseUrl))
        {
            releaseUrl = GitHubRepoUrl + "/releases";
        }

        var latestVersion = tagName.Trim().TrimStart('v', 'V');
        var isUpdateAvailable = IsNewerVersion(currentVersion, tagName);

        return new UpdateCheckResult(
            IsUpdateAvailable: isUpdateAvailable,
            CurrentVersion: currentVersion.Trim().TrimStart('v', 'V'),
            LatestVersion: latestVersion,
            TagName: tagName,
            ReleaseName: string.IsNullOrWhiteSpace(releaseName) ? tagName : releaseName,
            ReleaseUrl: releaseUrl,
            DownloadUrl: downloadUrl,
            ReleaseNotes: releaseNotes,
            PublishedAt: publishedAt);
    }

    public static string BuildUpdateLauncherScript(
        int parentPid,
        string installerPath,
        string installDir,
        string tempRoot)
    {
        var escInstaller = EscapeSingleQuotedPs(installerPath);
        var escInstallDir = EscapeSingleQuotedPs(installDir);
        var escTempRoot = EscapeSingleQuotedPs(tempRoot);

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$parentPid = {parentPid}");
        sb.AppendLine($"$installer = '{escInstaller}'");
        sb.AppendLine($"$installDir = '{escInstallDir}'");
        sb.AppendLine($"$tempRoot = '{escTempRoot}'");
        sb.AppendLine("$appExe = Join-Path $installDir 'DOpusWhisper.App.exe'");
        sb.AppendLine();
        sb.AppendLine("Write-Host 'Waiting for DOpus Transcribe to close...' -ForegroundColor Cyan");
        sb.AppendLine("for ($i = 0; $i -lt 30; $i++) {");
        sb.AppendLine("    if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }");
        sb.AppendLine("    Start-Sleep -Milliseconds 250");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("Get-Process -Name 'DOpusWhisper.App' -ErrorAction SilentlyContinue | Stop-Process -Force");
        sb.AppendLine("Start-Sleep -Milliseconds 500");
        sb.AppendLine();
        sb.AppendLine("try {");
        sb.AppendLine("    Write-Host 'Installing update...' -ForegroundColor Cyan");
        sb.AppendLine("    & $installer -InstallDir $installDir");
        sb.AppendLine("    Write-Host 'DOpus Transcribe updated successfully!' -ForegroundColor Green");
        sb.AppendLine("    Start-Sleep -Seconds 2");
        sb.AppendLine("    if (Test-Path $appExe) {");
        sb.AppendLine("        Start-Process -FilePath $appExe");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine("catch {");
        sb.AppendLine("    Write-Host ('Update failed: ' + $_.Exception.Message) -ForegroundColor Red");
        sb.AppendLine("    Read-Host 'Press Enter to close'");
        sb.AppendLine("}");
        sb.AppendLine("finally {");
        sb.AppendLine("    Start-Sleep -Milliseconds 500");
        sb.AppendLine("    if (Test-Path $tempRoot) {");
        sb.AppendLine("        Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        request.Headers.UserAgent.ParseAdd($"DOpusTranscribe/{currentVersion}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GitHub API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseLatestReleaseJson(json, currentVersion);
    }

    public async Task<string> DownloadAndStageUpdateAsync(
        string downloadUrl,
        string installDir,
        int currentPid,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"DOpusTranscribe-Update-{Guid.NewGuid():N}");
        var zipPath = Path.Combine(tempRoot, AssetFileName);
        var extractDir = Path.Combine(tempRoot, "extracted");
        Directory.CreateDirectory(tempRoot);

        using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
        request.Headers.UserAgent.ParseAdd("DOpusTranscribe");

        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Download failed with HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
            }

            var totalBytes = response.Content.Headers.ContentLength;
            await using var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                readTotal += read;
                if (totalBytes.HasValue && totalBytes.Value > 0)
                {
                    var pct = Math.Min(85.0, (double)readTotal / totalBytes.Value * 85.0);
                    progress?.Report((pct, $"Downloading update... {readTotal / 1048576.0:0.0} / {totalBytes.Value / 1048576.0:0.0} MB"));
                }
                else
                {
                    progress?.Report((45.0, $"Downloading update... {readTotal / 1048576.0:0.0} MB"));
                }
            }
        }

        progress?.Report((88, "Extracting update package..."));
        Directory.CreateDirectory(extractDir);
        await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true), cancellationToken)
            .ConfigureAwait(false);

        var candidate1 = Path.Combine(extractDir, "DOpusWhisper-win-x64", "Install-DOpusWhisper.ps1");
        var candidate2 = Path.Combine(extractDir, "Install-DOpusWhisper.ps1");
        string? installerPath = null;
        if (File.Exists(candidate1))
        {
            installerPath = candidate1;
        }
        else if (File.Exists(candidate2))
        {
            installerPath = candidate2;
        }
        else
        {
            installerPath = Directory.GetFiles(extractDir, "Install-DOpusWhisper.ps1", SearchOption.AllDirectories)
                .FirstOrDefault();
        }

        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
        {
            throw new FileNotFoundException("Update package did not contain Install-DOpusWhisper.ps1.");
        }

        var launcherPath = Path.Combine(tempRoot, "Apply-Update.ps1");
        var script = BuildUpdateLauncherScript(currentPid, installerPath, installDir, tempRoot);
        await File.WriteAllTextAsync(launcherPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken)
            .ConfigureAwait(false);

        progress?.Report((100, "Update ready. Closing DOpus Transcribe and launching installer..."));
        return launcherPath;
    }

    private static string GetStringProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString() ?? string.Empty;
        }
        return string.Empty;
    }

    private static string EscapeSingleQuotedPs(string value) => value.Replace("'", "''");
}
