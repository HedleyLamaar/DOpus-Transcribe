using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using Xunit;

namespace DOpusWhisper.Core.Tests;

public class OutputPathResolverTests : IDisposable
{
    private readonly string _tempDir;

    public OutputPathResolverTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dopus_whisper_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void EffectiveSaveMode_ReflectsMutuallyExclusiveToggles()
    {
        var s = new AppSettings { AutoSaveSameFolder = true, AutoSaveDefaultFolder = false };
        Assert.Equal(SaveDestinationMode.SameFolder, s.EffectiveSaveMode);

        s.AutoSaveSameFolder = false;
        s.AutoSaveDefaultFolder = true;
        Assert.Equal(SaveDestinationMode.DefaultFolder, s.EffectiveSaveMode);

        s.AutoSaveSameFolder = false;
        s.AutoSaveDefaultFolder = false;
        Assert.Equal(SaveDestinationMode.PromptSaveAs, s.EffectiveSaveMode);

        s.AutoSaveSameFolder = true;
        s.AutoSaveDefaultFolder = true;
        s.NormalizeSaveToggles();
        Assert.True(s.AutoSaveSameFolder);
        Assert.False(s.AutoSaveDefaultFolder);
    }

    [Fact]
    public void ResolveOutputPaths_UsesSameFolderAndDefaultFolder()
    {
        var audioDir = Path.Combine(_tempDir, "audio");
        var defaultDir = Path.Combine(_tempDir, "default_out");
        Directory.CreateDirectory(audioDir);
        Directory.CreateDirectory(defaultDir);
        var audio = Path.Combine(audioDir, "Voice Note.mp3");

        var settings = new AppSettings
        {
            WhisperCliPath = "/opt/whisper/whisper-cli",
            AutoSaveSameFolder = true,
            AutoSaveDefaultFolder = false,
            DefaultOutputFolder = defaultDir,
            ConflictResolution = ConflictResolution.AutoNewTimestamp
        };

        var same = OutputPathResolver.ResolveOutputPaths(audio, settings, OutputFormatFlags.Txt);
        Assert.Equal(Path.Combine(audioDir, "Voice Note.txt"), same[OutputFormatFlags.Txt]);

        settings.AutoSaveSameFolder = false;
        settings.AutoSaveDefaultFolder = true;
        var def = OutputPathResolver.ResolveOutputPaths(audio, settings, OutputFormatFlags.Txt);
        Assert.Equal(Path.Combine(defaultDir, "Voice Note.txt"), def[OutputFormatFlags.Txt]);
    }

    [Fact]
    public void ResolveOutputPaths_AutoNewTimestampAndCollisionCounter_AlignedAcrossFormats()
    {
        var audio = Path.Combine(_tempDir, "Meeting.wav");
        var stamp = new DateTime(2026, 12, 31, 14, 5, 30);
        var settings = new AppSettings
        {
            WhisperCliPath = "/opt/whisper/whisper-cli",
            AutoSaveSameFolder = true,
            ConflictResolution = ConflictResolution.AutoNewTimestamp
        };

        // Pre-create base .txt and first timestamp .srt so both collide
        File.WriteAllText(Path.Combine(_tempDir, "Meeting.txt"), "old");
        File.WriteAllText(Path.Combine(_tempDir, "Meeting_2026-12-31_140530.srt"), "old");

        var paths = OutputPathResolver.ResolveOutputPaths(
            audio, settings, OutputFormatFlags.Txt | OutputFormatFlags.Srt | OutputFormatFlags.Md, stamp);

        Assert.Equal(Path.Combine(_tempDir, "Meeting_2026-12-31_140530_2.txt"), paths[OutputFormatFlags.Txt]);
        Assert.Equal(Path.Combine(_tempDir, "Meeting_2026-12-31_140530_2.srt"), paths[OutputFormatFlags.Srt]);
        Assert.Equal(Path.Combine(_tempDir, "Meeting_2026-12-31_140530_2.md"), paths[OutputFormatFlags.Md]);
    }

    [Fact]
    public void ResolveOutputPaths_Overwrite_ReturnsBasePath()
    {
        var audio = Path.Combine(_tempDir, "Clip.ogg");
        File.WriteAllText(Path.Combine(_tempDir, "Clip.txt"), "existing");

        var settings = new AppSettings
        {
            WhisperCliPath = "/opt/whisper/whisper-cli",
            AutoSaveSameFolder = true,
            ConflictResolution = ConflictResolution.Overwrite
        };

        var paths = OutputPathResolver.ResolveOutputPaths(audio, settings, OutputFormatFlags.Txt);
        Assert.Equal(Path.Combine(_tempDir, "Clip.txt"), paths[OutputFormatFlags.Txt]);
    }

    [Fact]
    public void EnsureNotReadOnlyWhisperDirectory_BlocksProgramFilesWhisper()
    {
        var settings = new AppSettings
        {
            WhisperCliPath = @"C:\Program Files\whisper\whisper-cli.exe"
        };

        Assert.Throws<InvalidOperationException>(() =>
            OutputPathResolver.EnsureNotReadOnlyWhisperDirectory(@"C:\Program Files\whisper\output.txt", settings));
        Assert.Throws<InvalidOperationException>(() =>
            OutputPathResolver.EnsureNotReadOnlyWhisperDirectory(@"C:\Program Files\whisper\models\note.txt", settings));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }
}
