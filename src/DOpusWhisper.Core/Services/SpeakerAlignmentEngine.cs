using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public static class SpeakerAlignmentEngine
{
    public static void ApplyDiarization(
        TranscriptDocument document,
        DiarizationResult diarization,
        VoiceProfileStore profileStore,
        float voiceMatchThreshold)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(diarization);
        ArgumentNullException.ThrowIfNull(profileStore);

        if (document.Segments.Count == 0 || diarization.Intervals.Count == 0)
        {
            return;
        }

        // 1. Assign each segment to the diarization cluster with maximum overlap
        foreach (var seg in document.Segments)
        {
            var matchedCluster = FindBestClusterForSegment(seg, diarization.Intervals);
            seg.SpeakerClusterId = matchedCluster;
        }

        // 2. Match distinct cluster embeddings against saved voice profiles (greedy 1-to-1 best similarity first)
        document.ClusterEmbeddings = new Dictionary<int, float[]>(diarization.ClusterEmbeddings);
        var clusterToProfile = MatchClustersToProfiles(diarization.ClusterEmbeddings, profileStore, voiceMatchThreshold);

        // 3. Assign human-friendly labels in order of first appearance
        var clusterLabels = new Dictionary<int, string>();
        var unknownIndex = 1;

        foreach (var seg in document.Segments)
        {
            if (seg.SpeakerClusterId is not int clusterId) continue;

            if (!clusterLabels.TryGetValue(clusterId, out var label))
            {
                if (clusterToProfile.TryGetValue(clusterId, out var match))
                {
                    label = match.Profile.Name;
                }
                else
                {
                    label = $"Speaker {unknownIndex++}";
                }
                clusterLabels[clusterId] = label;
            }

            seg.SpeakerLabel = label;
            if (clusterToProfile.TryGetValue(clusterId, out var profMatch))
            {
                seg.MatchedProfileId = profMatch.Profile.Id;
                seg.MatchConfidence = profMatch.Similarity;
            }
            else
            {
                seg.MatchedProfileId = null;
                seg.MatchConfidence = null;
            }
        }

        document.ClusterLabels = clusterLabels;
        document.IsDiarized = true;
    }

    public static int? FindBestClusterForSegment(TranscriptSegment seg, IReadOnlyList<DiarizationInterval> intervals)
    {
        if (intervals.Count == 0) return null;

        var overlapBySpeaker = new Dictionary<int, double>();
        var segStart = seg.Start.TotalSeconds;
        var segEnd = Math.Max(segStart + 0.05, seg.End.TotalSeconds);

        foreach (var iv in intervals)
        {
            var ivStart = iv.Start.TotalSeconds;
            var ivEnd = iv.End.TotalSeconds;
            var overlap = Math.Min(segEnd, ivEnd) - Math.Max(segStart, ivStart);
            if (overlap > 0)
            {
                overlapBySpeaker[iv.SpeakerId] = overlapBySpeaker.GetValueOrDefault(iv.SpeakerId) + overlap;
            }
        }

        if (overlapBySpeaker.Count > 0)
        {
            return overlapBySpeaker.OrderByDescending(kv => kv.Value).First().Key;
        }

        // Fallback: nearest interval within 1.5s of segment midpoint
        var midpoint = (segStart + segEnd) * 0.5;
        int? nearestSpeaker = null;
        double minDist = 1.5;

        foreach (var iv in intervals)
        {
            var dist = midpoint < iv.Start.TotalSeconds
                ? iv.Start.TotalSeconds - midpoint
                : midpoint > iv.End.TotalSeconds
                    ? midpoint - iv.End.TotalSeconds
                    : 0;
            if (dist < minDist)
            {
                minDist = dist;
                nearestSpeaker = iv.SpeakerId;
            }
        }

        return nearestSpeaker;
    }

    public static Dictionary<int, VoiceMatchResult> MatchClustersToProfiles(
        IReadOnlyDictionary<int, float[]> clusterEmbeddings,
        VoiceProfileStore profileStore,
        float threshold)
    {
        var profiles = profileStore.GetAll();
        var candidates = new List<(int ClusterId, VoiceProfile Profile, float Similarity)>();

        foreach (var (clusterId, embedding) in clusterEmbeddings)
        {
            if (embedding.Length == 0) continue;
            var norm = VoiceProfileStore.NormalizeL2(embedding);

            foreach (var profile in profiles)
            {
                if (profile.CentroidEmbedding.Length != norm.Length) continue;
                var sim = VoiceProfileStore.CosineSimilarity(norm, profile.CentroidEmbedding);
                if (sim >= threshold)
                {
                    candidates.Add((clusterId, profile, sim));
                }
            }
        }

        var assignedClusters = new HashSet<int>();
        var assignedProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<int, VoiceMatchResult>();

        foreach (var c in candidates.OrderByDescending(x => x.Similarity))
        {
            if (assignedClusters.Contains(c.ClusterId) || assignedProfiles.Contains(c.Profile.Id))
                continue;

            result[c.ClusterId] = new VoiceMatchResult(c.Profile, c.Similarity);
            assignedClusters.Add(c.ClusterId);
            assignedProfiles.Add(c.Profile.Id);
        }

        return result;
    }

    public static int RenameSpeaker(TranscriptDocument document, int? clusterId, string oldLabel, string newLabel, string? profileId = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(newLabel);
        var trimmed = newLabel.Trim();
        var updated = 0;

        foreach (var seg in document.Segments)
        {
            var matchesCluster = clusterId.HasValue && seg.SpeakerClusterId == clusterId.Value;
            var matchesLabel = !string.IsNullOrWhiteSpace(oldLabel) &&
                               string.Equals(seg.SpeakerLabel, oldLabel, StringComparison.OrdinalIgnoreCase);

            if (matchesCluster || (!clusterId.HasValue && matchesLabel))
            {
                seg.SpeakerLabel = trimmed;
                if (profileId is not null)
                {
                    seg.MatchedProfileId = profileId;
                }
                updated++;
            }
        }

        if (clusterId.HasValue)
        {
            document.ClusterLabels[clusterId.Value] = trimmed;
        }
        else if (!string.IsNullOrWhiteSpace(oldLabel))
        {
            foreach (var key in document.ClusterLabels.Where(kv => string.Equals(kv.Value, oldLabel, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList())
            {
                document.ClusterLabels[key] = trimmed;
            }
        }

        return updated;
    }

    public static int RenameSingleSegment(TranscriptDocument document, TranscriptSegment segment, string newLabel, string? profileId = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentException.ThrowIfNullOrWhiteSpace(newLabel);

        if (!document.Segments.Contains(segment))
        {
            return 0;
        }

        segment.SpeakerLabel = newLabel.Trim();
        segment.SpeakerClusterId = null;
        segment.MatchedProfileId = profileId;
        return 1;
    }

    /// <summary>
    /// Simple agglomerative cosine-distance clustering used when pyannote segmentation model is unavailable.
    /// </summary>
    public static int[] ClusterEmbeddings(IReadOnlyList<float[]> embeddings, float distanceThreshold = 0.50f, int expectedClusters = -1)
    {
        var n = embeddings.Count;
        if (n == 0) return [];
        if (n == 1) return [0];

        var normalized = embeddings.Select(VoiceProfileStore.NormalizeL2).ToList();
        var clusters = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToList();

        float ClusterDistance(List<int> a, List<int> b)
        {
            // Average linkage cosine distance
            double total = 0;
            var pairs = 0;
            foreach (var i in a)
            {
                foreach (var j in b)
                {
                    total += 1.0 - VoiceProfileStore.CosineSimilarity(normalized[i], normalized[j]);
                    pairs++;
                }
            }
            return pairs == 0 ? 1f : (float)(total / pairs);
        }

        while (clusters.Count > 1)
        {
            if (expectedClusters > 0 && clusters.Count <= expectedClusters) break;

            var bestI = -1;
            var bestJ = -1;
            var bestDist = float.PositiveInfinity;

            for (var i = 0; i < clusters.Count; i++)
            {
                for (var j = i + 1; j < clusters.Count; j++)
                {
                    var d = ClusterDistance(clusters[i], clusters[j]);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestI = i;
                        bestJ = j;
                    }
                }
            }

            if (bestI < 0) break;
            if (expectedClusters <= 0 && bestDist > distanceThreshold) break;

            clusters[bestI].AddRange(clusters[bestJ]);
            clusters.RemoveAt(bestJ);
        }

        var assignments = new int[n];
        for (var c = 0; c < clusters.Count; c++)
        {
            foreach (var idx in clusters[c])
            {
                assignments[idx] = c;
            }
        }
        return assignments;
    }
}
