using DOpusWhisper.Core.Services;
using Xunit;

namespace DOpusWhisper.Core.Tests;

public class WhisperParserAndFormatTests
{
    [Theory]
    [InlineData("whisper_print_progress_callback: progress =   0%", true, 0)]
    [InlineData("whisper_print_progress_callback: progress = 37%", true, 37)]
    [InlineData("progress = 100%", true, 100)]
    [InlineData("progress=120%", true, 100)]
    [InlineData("no progress here", false, 0)]
    public void TryParseProgress_HandlesWhisperStderrLines(string line, bool expectedOk, int expectedPct)
    {
        var ok = WhisperProgressParser.TryParseProgress(line, out var pct);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedPct, pct);
    }

    [Fact]
    public void TryParseComputeDevice_DetectsCuda0()
    {
        var device = WhisperProgressParser.TryParseComputeDevice("ggml_cuda_init: found 1 CUDA devices: CUDA0: Quadro T2000");
        Assert.Equal("CUDA0", device);
    }

    [Fact]
    public void WhisperJsonParser_ParsesCliOutputAndVerboseJson()
    {
        const string cliJson = """
        {
          "transcription": [
            { "timestamps": { "from": "00:00:00,000", "to": "00:00:02,500" }, "offsets": { "from": 0, "to": 2500 }, "text": " Hello world. " },
            { "timestamps": { "from": "00:00:02,500", "to": "00:00:03,000" }, "offsets": { "from": 2500, "to": 3000 }, "text": "   " },
            { "timestamps": { "from": "00:00:03,000", "to": "00:00:05,200" }, "offsets": { "from": 3000, "to": 5200 }, "text": " Testing whisper. " }
          ]
        }
        """;

        var segs = WhisperJsonParser.Parse(cliJson);
        Assert.Equal(2, segs.Count);
        Assert.Equal("Hello world.", segs[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), segs[0].End);
        Assert.Equal("Testing whisper.", segs[1].Text);

        const string serverJson = """
        {
          "segments": [
            { "start": 1.2, "end": 4.5, "text": " Warm server line. " }
          ]
        }
        """;
        var sSegs = WhisperJsonParser.Parse(serverJson);
        Assert.Single(sSegs);
        Assert.Equal("Warm server line.", sSegs[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(1.2), sSegs[0].Start);
    }

    [Fact]
    public void MediaFormatSupport_FiltersNativeVsExtendedWithoutFfmpeg()
    {
        Assert.True(MediaFormatSupport.IsSupported("/tmp/a.wav", configuredFfmpegPath: null));
        Assert.True(MediaFormatSupport.IsSupported("/tmp/b.MP3", configuredFfmpegPath: null));
        Assert.True(MediaFormatSupport.IsSupported("/tmp/c.flac", configuredFfmpegPath: null));
        Assert.True(MediaFormatSupport.IsSupported("/tmp/d.ogg", configuredFfmpegPath: null));
        Assert.False(MediaFormatSupport.IsSupported("/tmp/e.tmp", configuredFfmpegPath: null));
        Assert.False(MediaFormatSupport.IsSupported("/tmp/f.crdownload", configuredFfmpegPath: null));

        // Create a dummy executable file to simulate FFmpeg presence
        var fakeFfmpeg = Path.Combine(Path.GetTempPath(), $"fake_ffmpeg_{Guid.NewGuid():N}");
        File.WriteAllText(fakeFfmpeg, "stub");
        try
        {
            Assert.True(MediaFormatSupport.IsSupported("/tmp/video.m4a", fakeFfmpeg));
            Assert.True(MediaFormatSupport.IsSupported("/tmp/video.mp4", fakeFfmpeg));
        }
        finally
        {
            File.Delete(fakeFfmpeg);
        }
    }
}
