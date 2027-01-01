using DOpusWhisper.Core.Services;
using Xunit;

namespace DOpusWhisper.Core.Tests;

public sealed class GitHubUpdateServiceTests
{
    [Theory]
    [InlineData("1.0.4", "v1.0.4", false)]
    [InlineData("1.0.4.0", "v1.0.4", false)]
    [InlineData("1.0.4", "v1.0.5", true)]
    [InlineData("1.0.5", "v1.0.4", false)]
    [InlineData("1.0.4", "v1.1.0", true)]
    [InlineData("1.0.4+abc123", "v1.0.4", false)]
    public void IsNewerVersion_ComparesNormalizedVersions(string current, string latestTag, bool expected)
    {
        Assert.Equal(expected, GitHubUpdateService.IsNewerVersion(current, latestTag));
    }

    [Fact]
    public void ParseLatestReleaseJson_ExtractsMatchingAssetAndFlagsUpdate()
    {
        const string json = """
        {
          "tag_name": "v1.0.5",
          "name": "v1.0.5 - New Features",
          "html_url": "https://github.com/HedleyLamaar/DOpus-Transcribe/releases/tag/v1.0.5",
          "body": "Bug fixes and improvements.",
          "published_at": "2027-01-02T12:00:00Z",
          "assets": [
            {
              "name": "checksums.txt",
              "browser_download_url": "https://example.com/checksums.txt"
            },
            {
              "name": "DOpusWhisper-win-x64.zip",
              "browser_download_url": "https://github.com/HedleyLamaar/DOpus-Transcribe/releases/download/v1.0.5/DOpusWhisper-win-x64.zip"
            }
          ]
        }
        """;

        var result = GitHubUpdateService.ParseLatestReleaseJson(json, "1.0.4");

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.4", result.CurrentVersion);
        Assert.Equal("1.0.5", result.LatestVersion);
        Assert.Equal("v1.0.5", result.TagName);
        Assert.Equal("v1.0.5 - New Features", result.ReleaseName);
        Assert.Equal("https://github.com/HedleyLamaar/DOpus-Transcribe/releases/tag/v1.0.5", result.ReleaseUrl);
        Assert.Equal("https://github.com/HedleyLamaar/DOpus-Transcribe/releases/download/v1.0.5/DOpusWhisper-win-x64.zip", result.DownloadUrl);
        Assert.Equal("Bug fixes and improvements.", result.ReleaseNotes);
        Assert.NotNull(result.PublishedAt);
    }

    [Fact]
    public void ParseLatestReleaseJson_SameVersionIsNotUpdate()
    {
        const string json = """
        {
          "tag_name": "v1.0.4",
          "name": "v1.0.4",
          "html_url": "https://github.com/HedleyLamaar/DOpus-Transcribe/releases/tag/v1.0.4",
          "assets": []
        }
        """;

        var result = GitHubUpdateService.ParseLatestReleaseJson(json, "1.0.4");

        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(GitHubUpdateService.FallbackDownloadUrl, result.DownloadUrl);
    }

    [Fact]
    public void BuildUpdateLauncherScript_IsPureAsciiAndEscapesQuotes()
    {
        var script = GitHubUpdateService.BuildUpdateLauncherScript(
            parentPid: 4242,
            installerPath: @"C:\Users\O'Brien\Temp\Install-DOpusWhisper.ps1",
            installDir: @"C:\Users\O'Brien\AppData\Local\DOpusWhisper",
            tempRoot: @"C:\Users\O'Brien\Temp\Update 1");

        Assert.All(script, ch => Assert.True(ch <= 127, $"Non-ASCII character found: U+{(int)ch:X4}"));
        Assert.Contains("$parentPid = 4242", script);
        Assert.Contains(@"C:\Users\O''Brien\Temp\Install-DOpusWhisper.ps1", script);
        Assert.Contains(@"C:\Users\O''Brien\AppData\Local\DOpusWhisper", script);
        Assert.Contains("-InstallDir $installDir", script);
        Assert.Contains("DOpusWhisper.App.exe", script);
    }
}
