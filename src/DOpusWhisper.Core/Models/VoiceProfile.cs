namespace DOpusWhisper.Core.Models;

public sealed class VoiceProfileSample
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SourceAudioPath { get; set; } = string.Empty;
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public double? StartSeconds { get; set; }
    public double? EndSeconds { get; set; }
    public float[] Embedding { get; set; } = [];
}

public sealed class VoiceProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public DateTime? LastAssignedAt { get; set; }
    public string ColorHex { get; set; } = string.Empty;
    public float[] CentroidEmbedding { get; set; } = [];
    public List<VoiceProfileSample> Samples { get; set; } = [];
    public int EmbeddingDim => CentroidEmbedding.Length;
    public int SampleCount => Samples.Count;
}

public sealed class DiarizationInterval
{
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }
    public int SpeakerId { get; set; }
}

public sealed class DiarizationResult
{
    public List<DiarizationInterval> Intervals { get; set; } = [];
    public Dictionary<int, float[]> ClusterEmbeddings { get; set; } = [];
    public bool UsedFallbackClustering { get; set; }
    public string? DiagnosticNote { get; set; }
}
