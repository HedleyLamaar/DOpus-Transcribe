namespace DOpusWhisper.Core.Models;

public sealed class TranscriptSegment
{
    public int Index { get; set; }
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }
    public string Text { get; set; } = string.Empty;
    public int? SpeakerClusterId { get; set; }
    public string? SpeakerLabel { get; set; }
    public string? MatchedProfileId { get; set; }
    public float? MatchConfidence { get; set; }

    public string StartTimestampShort =>
        Start.TotalHours >= 1
            ? Start.ToString(@"h\:mm\:ss")
            : Start.ToString(@"mm\:ss");

    public string EndTimestampShort =>
        End.TotalHours >= 1
            ? End.ToString(@"h\:mm\:ss")
            : End.ToString(@"mm\:ss");
}

public sealed class TranscriptDocument
{
    public string SourceFilePath { get; set; } = string.Empty;
    public string SourceFileName { get; set; } = string.Empty;
    public DateTime FileCreatedAt { get; set; }
    public TimeSpan AudioDuration { get; set; }
    public DateTime TranscribedAt { get; set; } = DateTime.Now;
    public string ModelName { get; set; } = string.Empty;
    public string Language { get; set; } = "en";
    public string ComputeDevice { get; set; } = "Unknown";
    public TimeSpan ProcessingTime { get; set; }
    public bool IsDiarized { get; set; }
    public List<TranscriptSegment> Segments { get; set; } = [];
    public Dictionary<int, float[]> ClusterEmbeddings { get; set; } = [];
    public Dictionary<int, string> ClusterLabels { get; set; } = [];

    public IReadOnlyList<string> UniqueSpeakers =>
        Segments
            .Select(s => s.SpeakerLabel)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public double? RealTimeFactor =>
        ProcessingTime.TotalSeconds > 0.05 && AudioDuration.TotalSeconds > 0
            ? AudioDuration.TotalSeconds / ProcessingTime.TotalSeconds
            : null;
}
