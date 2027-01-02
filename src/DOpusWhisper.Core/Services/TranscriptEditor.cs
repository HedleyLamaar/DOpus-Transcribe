using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public static class TranscriptEditor
{
    public static bool UpdateSegmentText(TranscriptSegment segment, string newText)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var updated = newText ?? string.Empty;
        if (string.Equals(segment.Text, updated, StringComparison.Ordinal))
        {
            return false;
        }

        segment.Text = updated;
        return true;
    }

    public static TranscriptSegment? SplitSegment(TranscriptDocument document, TranscriptSegment segment, int caretIndex)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(segment);

        var idx = document.Segments.IndexOf(segment);
        if (idx < 0) return null;

        var text = segment.Text ?? string.Empty;
        if (text.Length < 2) return null;

        var clamped = Math.Clamp(caretIndex, 0, text.Length);
        var before = text[..clamped].TrimEnd();
        var after = text[clamped..].TrimStart();
        if (string.IsNullOrEmpty(before) || string.IsNullOrEmpty(after))
        {
            return null;
        }

        var totalTicks = Math.Max(0L, (segment.End - segment.Start).Ticks);
        var offsetTicks = (long)Math.Round(totalTicks * ((double)clamped / text.Length));
        offsetTicks = (offsetTicks / TimeSpan.TicksPerMillisecond) * TimeSpan.TicksPerMillisecond;
        var splitTime = segment.Start + TimeSpan.FromTicks(offsetTicks);
        if (splitTime < segment.Start) splitTime = segment.Start;
        if (splitTime > segment.End) splitTime = segment.End;

        var originalEnd = segment.End;
        segment.Text = before;
        segment.End = splitTime;

        var newSegment = new TranscriptSegment
        {
            Index = idx + 1,
            Start = splitTime,
            End = originalEnd,
            Text = after,
            SpeakerClusterId = segment.SpeakerClusterId,
            SpeakerLabel = segment.SpeakerLabel,
            MatchedProfileId = segment.MatchedProfileId,
            MatchConfidence = segment.MatchConfidence
        };

        document.Segments.Insert(idx + 1, newSegment);
        for (var i = 0; i < document.Segments.Count; i++)
        {
            document.Segments[i].Index = i;
        }

        return newSegment;
    }
}
