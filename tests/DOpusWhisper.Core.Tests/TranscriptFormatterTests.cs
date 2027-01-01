using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using Xunit;

namespace DOpusWhisper.Core.Tests;

public class TranscriptFormatterTests
{
    private static TranscriptDocument BuildSampleDoc(bool diarized = true) => new()
    {
        SourceFilePath = @"E:\Downloads\Audio Message.mp3",
        SourceFileName = "Audio Message.mp3",
        FileCreatedAt = new DateTime(2026, 12, 31, 13, 40, 0),
        AudioDuration = TimeSpan.FromSeconds(125),
        TranscribedAt = new DateTime(2026, 12, 31, 14, 0, 0),
        ModelName = "ggml-large-v3-turbo-q5_0.bin",
        Language = "en",
        IsDiarized = diarized,
        Segments =
        [
            new TranscriptSegment
            {
                Index = 0,
                Start = TimeSpan.FromSeconds(0),
                End = TimeSpan.FromSeconds(3.5),
                Text = "Hey, quick update on the Thursday build.",
                SpeakerClusterId = diarized ? 0 : null,
                SpeakerLabel = diarized ? "Alex" : null
            },
            new TranscriptSegment
            {
                Index = 1,
                Start = TimeSpan.FromSeconds(3.6),
                End = TimeSpan.FromSeconds(6.2),
                Text = "All checks are green.",
                SpeakerClusterId = diarized ? 0 : null,
                SpeakerLabel = diarized ? "Alex" : null
            },
            new TranscriptSegment
            {
                Index = 2,
                Start = TimeSpan.FromSeconds(6.5),
                End = TimeSpan.FromSeconds(10.0),
                Text = "Sounds great, thanks!",
                SpeakerClusterId = diarized ? 1 : null,
                SpeakerLabel = diarized ? "Jordan" : null
            }
        ]
    };

    [Fact]
    public void FormatTxt_PlainAndDiarizedAndTimestamped()
    {
        var plain = TranscriptFormatter.FormatTxt(BuildSampleDoc(diarized: false), false, false);
        Assert.Equal("Hey, quick update on the Thursday build. All checks are green. Sounds great, thanks!", plain);

        var diarized = TranscriptFormatter.FormatTxt(BuildSampleDoc(diarized: true), false, true);
        Assert.Contains("Alex: Hey, quick update on the Thursday build. All checks are green.", diarized);
        Assert.Contains("Jordan: Sounds great, thanks!", diarized);

        var stamped = TranscriptFormatter.FormatTxt(BuildSampleDoc(diarized: true), true, true);
        Assert.Contains("[00:00] [Alex] Hey, quick update on the Thursday build.", stamped);
        Assert.Contains("[00:06] [Jordan] Sounds great, thanks!", stamped);
    }

    [Fact]
    public void FormatSrt_And_FormatVtt_ProduceValidCueSyntax()
    {
        var doc = BuildSampleDoc();
        var srt = TranscriptFormatter.FormatSrt(doc, includeSpeakers: true);
        Assert.Contains("1" + Environment.NewLine + "00:00:00,000 --> 00:00:03,500", srt);
        Assert.Contains("[Alex] Hey, quick update on the Thursday build.", srt);
        Assert.Contains("00:00:06,500 --> 00:00:10,000", srt);

        var vtt = TranscriptFormatter.FormatVtt(doc, includeSpeakers: true);
        Assert.StartsWith("WEBVTT", vtt);
        Assert.Contains("00:00:00.000 --> 00:00:03.500", vtt);
        Assert.Contains("<v Jordan>Sounds great, thanks!</v>", vtt);
    }

    [Fact]
    public void FormatMarkdown_ContainsYamlFrontmatterAndBoldSpeakers()
    {
        var md = TranscriptFormatter.FormatMarkdown(BuildSampleDoc(), includeTimestamps: true, includeSpeakers: true);
        Assert.StartsWith("---", md);
        Assert.Contains("source_file: \"Audio Message.mp3\"", md);
        Assert.Contains("model: \"ggml-large-v3-turbo-q5_0.bin\"", md);
        Assert.Contains("- \"Alex\"", md);
        Assert.Contains("- \"Jordan\"", md);
        Assert.Contains("**Alex** *[00:00]*", md);
        Assert.Contains("**Jordan** *[00:06]*", md);
    }
}
