using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using Xunit;

namespace DOpusWhisper.Core.Tests;

public sealed class TranscriptEditorTests
{
    [Fact]
    public void UpdateSegmentText_UpdatesOnlyWhenChanged()
    {
        var seg = new TranscriptSegment { Index = 0, Text = "Hello world" };

        Assert.False(TranscriptEditor.UpdateSegmentText(seg, "Hello world"));
        Assert.True(TranscriptEditor.UpdateSegmentText(seg, "Hello there"));
        Assert.Equal("Hello there", seg.Text);
    }

    [Fact]
    public void SplitSegment_MidLineInterpolatesTimestampPreservesSpeakerAndRenumbers()
    {
        var doc = new TranscriptDocument
        {
            Segments =
            [
                new TranscriptSegment
                {
                    Index = 0,
                    Start = TimeSpan.FromSeconds(0),
                    End = TimeSpan.FromSeconds(10),
                    Text = "First half Second half",
                    SpeakerClusterId = 2,
                    SpeakerLabel = "John Smith",
                    MatchedProfileId = "prof-1",
                    MatchConfidence = 0.85f
                },
                new TranscriptSegment
                {
                    Index = 1,
                    Start = TimeSpan.FromSeconds(10),
                    End = TimeSpan.FromSeconds(15),
                    Text = "Next entry",
                    SpeakerLabel = "Laura"
                }
            ]
        };

        // Total length 22, split at index 11 (exact midpoint)
        var added = TranscriptEditor.SplitSegment(doc, doc.Segments[0], 11);

        Assert.NotNull(added);
        Assert.Equal(3, doc.Segments.Count);
        Assert.Equal(0, doc.Segments[0].Index);
        Assert.Equal(1, doc.Segments[1].Index);
        Assert.Equal(2, doc.Segments[2].Index);

        Assert.Equal("First half", doc.Segments[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(0), doc.Segments[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(5), doc.Segments[0].End);

        Assert.Same(added, doc.Segments[1]);
        Assert.Equal("Second half", added!.Text);
        Assert.Equal(TimeSpan.FromSeconds(5), added.Start);
        Assert.Equal(TimeSpan.FromSeconds(10), added.End);
        Assert.Equal("John Smith", added.SpeakerLabel);
        Assert.Equal(2, added.SpeakerClusterId);
        Assert.Equal("prof-1", added.MatchedProfileId);
        Assert.Equal(0.85f, added.MatchConfidence);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void SplitSegment_AtBoundaryReturnsNullWithoutMutation(int caretIndex)
    {
        var seg = new TranscriptSegment
        {
            Index = 0,
            Start = TimeSpan.FromSeconds(1),
            End = TimeSpan.FromSeconds(5),
            Text = "Hello world",
            SpeakerLabel = "Alice"
        };
        var doc = new TranscriptDocument { Segments = [seg] };

        var added = TranscriptEditor.SplitSegment(doc, seg, caretIndex);

        Assert.Null(added);
        Assert.Single(doc.Segments);
        Assert.Equal("Hello world", seg.Text);
        Assert.Equal(TimeSpan.FromSeconds(5), seg.End);
    }

    [Fact]
    public void SplitSegment_WhitespaceOnlySideReturnsNullWithoutMutation()
    {
        var seg = new TranscriptSegment
        {
            Index = 0,
            Start = TimeSpan.FromSeconds(1),
            End = TimeSpan.FromSeconds(5),
            Text = "   Hello"
        };
        var doc = new TranscriptDocument { Segments = [seg] };

        Assert.Null(TranscriptEditor.SplitSegment(doc, seg, 3));
        Assert.Single(doc.Segments);
        Assert.Equal("   Hello", seg.Text);
    }
}
