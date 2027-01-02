using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using Xunit;

namespace DOpusWhisper.Core.Tests;

public class VoiceProfileAndAlignmentTests : IDisposable
{
    private readonly string _tempDir;

    public VoiceProfileAndAlignmentTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dopus_voice_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void VoiceProfileStore_NormalizesComputesCentroidAndPersists()
    {
        var store = new VoiceProfileStore(_tempDir);
        store.AddOrAppendSample("Alex", [3f, 0f, 0f], "clip1.wav");
        store.AddOrAppendSample("Alex", [1f, 0.1f, 0f], "clip2.wav");
        store.AddOrAppendSample("Jordan", [0f, 5f, 0f], "clip3.wav");

        var reloaded = new VoiceProfileStore(_tempDir);
        Assert.Equal(2, reloaded.GetAll().Count);

        var alex = reloaded.GetByName("alex")!;
        Assert.Equal(2, alex.SampleCount);
        var normSq = alex.CentroidEmbedding.Sum(x => x * x);
        Assert.InRange(normSq, 0.999f, 1.001f);

        var match = reloaded.FindBestMatch([0.98f, 0.05f, 0f], threshold: 0.7f);
        Assert.NotNull(match);
        Assert.Equal("Alex", match!.Profile.Name);

        var noMatch = reloaded.FindBestMatch([0f, 0f, 1f], threshold: 0.7f);
        Assert.Null(noMatch);
    }

    [Fact]
    public void SpeakerAlignmentEngine_AlignsByOverlapAndAssignsOneToOneProfiles()
    {
        var store = new VoiceProfileStore(_tempDir);
        store.AddOrAppendSample("Alex", [1f, 0f, 0f], "a.wav");
        store.AddOrAppendSample("Jordan", [0f, 1f, 0f], "j.wav");

        var doc = new TranscriptDocument
        {
            SourceFileName = "call.wav",
            Segments =
            [
                new TranscriptSegment { Index = 0, Start = TimeSpan.FromSeconds(0), End = TimeSpan.FromSeconds(4), Text = "Hi" },
                new TranscriptSegment { Index = 1, Start = TimeSpan.FromSeconds(4.2), End = TimeSpan.FromSeconds(8), Text = "Hey" },
                new TranscriptSegment { Index = 2, Start = TimeSpan.FromSeconds(8.2), End = TimeSpan.FromSeconds(11), Text = "Who is this?" }
            ]
        };

        var diar = new DiarizationResult
        {
            Intervals =
            [
                new DiarizationInterval { Start = TimeSpan.FromSeconds(0), End = TimeSpan.FromSeconds(4.1), SpeakerId = 0 },
                new DiarizationInterval { Start = TimeSpan.FromSeconds(4.1), End = TimeSpan.FromSeconds(8.1), SpeakerId = 1 },
                new DiarizationInterval { Start = TimeSpan.FromSeconds(8.1), End = TimeSpan.FromSeconds(12), SpeakerId = 2 }
            ],
            ClusterEmbeddings = new Dictionary<int, float[]>
            {
                [0] = [0.99f, 0.05f, 0f],
                [1] = [0.02f, 0.99f, 0f],
                [2] = [0f, 0f, 1f]
            }
        };

        SpeakerAlignmentEngine.ApplyDiarization(doc, diar, store, voiceMatchThreshold: 0.65f);
        Assert.True(doc.IsDiarized);
        Assert.Equal("Alex", doc.Segments[0].SpeakerLabel);
        Assert.Equal("Jordan", doc.Segments[1].SpeakerLabel);
        Assert.Equal("Speaker 1", doc.Segments[2].SpeakerLabel);

        var updated = SpeakerAlignmentEngine.RenameSpeaker(doc, 2, "Speaker 1", "Taylor");
        Assert.Equal(1, updated);
        Assert.Equal("Taylor", doc.Segments[2].SpeakerLabel);
    }

    [Fact]
    public void ClusterEmbeddings_SeparatesDistinctVectors()
    {
        var vectors = new List<float[]>
        {
            new float[] { 1f, 0f, 0f },
            new float[] { 0.98f, 0.05f, 0f },
            new float[] { 0f, 1f, 0f },
            new float[] { 0.02f, 0.99f, 0f }
        };

        var labels = SpeakerAlignmentEngine.ClusterEmbeddings(vectors, distanceThreshold: 0.35f);
        Assert.Equal(labels[0], labels[1]);
        Assert.Equal(labels[2], labels[3]);
        Assert.NotEqual(labels[0], labels[2]);
    }

    [Fact]
    public void VoiceProfileStore_OrdersByMostRecentlyAssignedAndPersists()
    {
        var store = new VoiceProfileStore(_tempDir);
        store.AddOrAppendSample("First", [1f, 0f, 0f], "a.wav");
        Thread.Sleep(15);
        store.AddOrAppendSample("Second", [0f, 1f, 0f], "b.wav");

        var initial = store.GetAllOrderedByRecent();
        Assert.Equal("Second", initial[0].Name);

        Thread.Sleep(15);
        Assert.True(store.MarkAssigned("first"));

        var reloaded = new VoiceProfileStore(_tempDir);
        var ordered = reloaded.GetAllOrderedByRecent();
        Assert.Equal("First", ordered[0].Name);
        Assert.Equal("Second", ordered[1].Name);
        Assert.NotNull(ordered[0].LastAssignedAt);
    }

    [Fact]
    public void SpeakerAlignmentEngine_RenameSingleSegment_DetachesFromCluster()
    {
        var seg1 = new TranscriptSegment { Index = 0, SpeakerClusterId = 3, SpeakerLabel = "Speaker 4", Text = "One" };
        var seg2 = new TranscriptSegment { Index = 1, SpeakerClusterId = 3, SpeakerLabel = "Speaker 4", Text = "Two" };
        var doc = new TranscriptDocument { Segments = [seg1, seg2], ClusterLabels = new() { [3] = "Speaker 4" } };

        var singleCount = SpeakerAlignmentEngine.RenameSingleSegment(doc, seg1, "John Smith", "prof-john");
        Assert.Equal(1, singleCount);
        Assert.Equal("John Smith", seg1.SpeakerLabel);
        Assert.Null(seg1.SpeakerClusterId);
        Assert.Equal("prof-john", seg1.MatchedProfileId);
        Assert.Equal("Speaker 4", seg2.SpeakerLabel);

        var bulkCount = SpeakerAlignmentEngine.RenameSpeaker(doc, 3, "Speaker 4", "Laura Holliday", "prof-laura");
        Assert.Equal(1, bulkCount);
        Assert.Equal("John Smith", seg1.SpeakerLabel);
        Assert.Equal("Laura Holliday", seg2.SpeakerLabel);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }
}
