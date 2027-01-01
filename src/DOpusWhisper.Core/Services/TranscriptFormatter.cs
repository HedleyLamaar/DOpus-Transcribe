using System.Text;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public static class TranscriptFormatter
{
    public static string Format(
        TranscriptDocument doc,
        OutputFormatFlags format,
        bool includeTimestampsInTxt,
        bool includeSpeakers) => format switch
    {
        OutputFormatFlags.Txt => FormatTxt(doc, includeTimestampsInTxt, includeSpeakers),
        OutputFormatFlags.Srt => FormatSrt(doc, includeSpeakers),
        OutputFormatFlags.Vtt => FormatVtt(doc, includeSpeakers),
        OutputFormatFlags.Md => FormatMarkdown(doc, includeTimestampsInTxt, includeSpeakers),
        _ => FormatTxt(doc, includeTimestampsInTxt, includeSpeakers)
    };

    public static string FormatTxt(TranscriptDocument doc, bool includeTimestamps, bool includeSpeakers)
    {
        var sb = new StringBuilder();
        string? lastSpeaker = null;

        if (!includeTimestamps && !doc.IsDiarized)
        {
            for (var i = 0; i < doc.Segments.Count; i++)
            {
                var text = doc.Segments[i].Text.Trim();
                if (string.IsNullOrEmpty(text)) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(text);
            }
            return sb.ToString().Trim();
        }

        foreach (var seg in doc.Segments)
        {
            var text = seg.Text.Trim();
            if (string.IsNullOrEmpty(text)) continue;

            var hasSpeaker = includeSpeakers && !string.IsNullOrWhiteSpace(seg.SpeakerLabel);

            if (includeTimestamps)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append('[').Append(seg.StartTimestampShort).Append("] ");
                if (hasSpeaker)
                {
                    sb.Append('[').Append(seg.SpeakerLabel).Append("] ");
                }
                sb.Append(text);
            }
            else if (hasSpeaker)
            {
                if (!string.Equals(lastSpeaker, seg.SpeakerLabel, StringComparison.Ordinal))
                {
                    if (sb.Length > 0) sb.AppendLine().AppendLine();
                    sb.Append(seg.SpeakerLabel).Append(": ").Append(text);
                    lastSpeaker = seg.SpeakerLabel;
                }
                else
                {
                    sb.Append(' ').Append(text);
                }
            }
            else
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(text);
            }
        }

        return sb.ToString().Trim();
    }

    public static string FormatSrt(TranscriptDocument doc, bool includeSpeakers)
    {
        var sb = new StringBuilder();
        var cue = 1;

        foreach (var seg in doc.Segments)
        {
            var text = seg.Text.Trim();
            if (string.IsNullOrEmpty(text)) continue;

            sb.AppendLine(cue.ToString());
            sb.Append(FormatSrtTime(seg.Start))
              .Append(" --> ")
              .AppendLine(FormatSrtTime(seg.End));

            if (includeSpeakers && !string.IsNullOrWhiteSpace(seg.SpeakerLabel))
            {
                sb.Append('[').Append(seg.SpeakerLabel).Append("] ");
            }
            sb.AppendLine(text);
            sb.AppendLine();
            cue++;
        }

        return sb.ToString().TrimEnd() + (sb.Length > 0 ? Environment.NewLine : string.Empty);
    }

    public static string FormatVtt(TranscriptDocument doc, bool includeSpeakers)
    {
        var sb = new StringBuilder();
        sb.AppendLine("WEBVTT");
        sb.AppendLine();

        foreach (var seg in doc.Segments)
        {
            var text = seg.Text.Trim();
            if (string.IsNullOrEmpty(text)) continue;

            sb.Append(FormatVttTime(seg.Start))
              .Append(" --> ")
              .AppendLine(FormatVttTime(seg.End));

            if (includeSpeakers && !string.IsNullOrWhiteSpace(seg.SpeakerLabel))
            {
                sb.Append("<v ").Append(seg.SpeakerLabel).Append('>').Append(text).AppendLine("</v>");
            }
            else
            {
                sb.AppendLine(text);
            }
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    public static string FormatMarkdown(TranscriptDocument doc, bool includeTimestamps, bool includeSpeakers)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.Append("source_file: ").AppendLine(EscapeYaml(doc.SourceFileName));
        sb.Append("source_path: ").AppendLine(EscapeYaml(doc.SourceFilePath));
        if (doc.FileCreatedAt != default)
        {
            sb.Append("created: ").AppendLine(doc.FileCreatedAt.ToString("yyyy-MM-ddTHH:mm:ss"));
        }
        sb.Append("duration: ").AppendLine(EscapeYaml(FormatDuration(doc.AudioDuration)));
        sb.Append("transcribed_at: ").AppendLine(doc.TranscribedAt.ToString("yyyy-MM-ddTHH:mm:ss"));
        sb.Append("model: ").AppendLine(EscapeYaml(doc.ModelName));
        sb.Append("language: ").AppendLine(EscapeYaml(doc.Language));
        if (doc.UniqueSpeakers.Count > 0 && includeSpeakers)
        {
            sb.AppendLine("speakers:");
            foreach (var spk in doc.UniqueSpeakers)
            {
                sb.Append("  - ").AppendLine(EscapeYaml(spk));
            }
        }
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append("# ").AppendLine(Path.GetFileNameWithoutExtension(doc.SourceFileName));
        sb.AppendLine();

        string? lastSpeaker = null;
        var hasContent = false;

        foreach (var seg in doc.Segments)
        {
            var text = seg.Text.Trim();
            if (string.IsNullOrEmpty(text)) continue;

            var hasSpeaker = includeSpeakers && !string.IsNullOrWhiteSpace(seg.SpeakerLabel);
            if (hasSpeaker)
            {
                if (!string.Equals(lastSpeaker, seg.SpeakerLabel, StringComparison.Ordinal))
                {
                    if (hasContent) sb.AppendLine().AppendLine();
                    sb.Append("**").Append(seg.SpeakerLabel).Append("**");
                    if (includeTimestamps)
                    {
                        sb.Append(" *[").Append(seg.StartTimestampShort).Append("]*");
                    }
                    sb.AppendLine();
                    sb.Append(text);
                    lastSpeaker = seg.SpeakerLabel;
                }
                else
                {
                    if (includeTimestamps)
                    {
                        sb.AppendLine().Append("*[").Append(seg.StartTimestampShort).Append("]* ").Append(text);
                    }
                    else
                    {
                        sb.Append(' ').Append(text);
                    }
                }
            }
            else if (includeTimestamps)
            {
                if (hasContent) sb.AppendLine().AppendLine();
                sb.Append("- **[").Append(seg.StartTimestampShort).Append("]** ").Append(text);
            }
            else
            {
                if (hasContent) sb.Append(' ');
                sb.Append(text);
            }

            hasContent = true;
        }

        sb.AppendLine();
        return sb.ToString();
    }

    private static string FormatSrtTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00},{ts.Milliseconds:000}";
    }

    private static string FormatVttTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}";
    }

    private static string FormatDuration(TimeSpan ts) =>
        ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");

    private static string EscapeYaml(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        var escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{escaped}\"";
    }
}
