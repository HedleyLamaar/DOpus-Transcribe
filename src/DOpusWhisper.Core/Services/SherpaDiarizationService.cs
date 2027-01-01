using DOpusWhisper.Core.Models;
using SherpaOnnx;

namespace DOpusWhisper.Core.Services;

public interface IAudioSampleDecoder
{
    /// <summary>
    /// Decodes an audio file to 16 kHz mono IEEE float PCM samples in [-1, 1].
    /// </summary>
    float[] DecodeToMono16k(string filePath, string? ffmpegPath = null);
}

public sealed class SherpaDiarizationService
{
    public const int TargetSampleRate = 16000;
    private const int MaxChunkSamples = TargetSampleRate * 10; // 10s chunks avoid multi-chunk edge cases
    private const int MaxClusterAudioSeconds = 24;

    private readonly IAudioSampleDecoder _decoder;

    public SherpaDiarizationService(IAudioSampleDecoder decoder)
    {
        _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
    }

    public static bool CanRunFullDiarization(AppSettings settings) =>
        File.Exists(settings.SegmentationModelPath) && File.Exists(settings.EmbeddingModelPath);

    public static bool CanExtractEmbeddings(AppSettings settings) =>
        File.Exists(settings.EmbeddingModelPath);

    public static float[] SanitizeSamples(float[] samples)
    {
        var clean = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            var v = samples[i];
            if (!float.IsFinite(v)) clean[i] = 0f;
            else if (v > 1f) clean[i] = 1f;
            else if (v < -1f) clean[i] = -1f;
            else clean[i] = v;
        }
        return clean;
    }

    public Task<DiarizationResult> DiarizeAsync(
        string audioFilePath,
        IReadOnlyList<TranscriptSegment> whisperSegments,
        AppSettings settings,
        IProgress<(double Percent, string Stage)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!CanExtractEmbeddings(settings))
            {
                return new DiarizationResult
                {
                    DiagnosticNote = "Diarization embedding model is not installed. Download models in Settings → Voice Profiles."
                };
            }

            progress?.Report((5, "Decoding audio for speaker analysis…"));
            var rawSamples = _decoder.DecodeToMono16k(audioFilePath, settings.FfmpegPath);
            if (rawSamples.Length < TargetSampleRate / 2)
            {
                return new DiarizationResult { DiagnosticNote = "Audio too short for speaker diarization." };
            }

            var samples = SanitizeSamples(rawSamples);
            cancellationToken.ThrowIfCancellationRequested();

            if (CanRunFullDiarization(settings))
            {
                try
                {
                    return RunPyannotePipeline(samples, settings, progress, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Fallback gracefully to segment-embedding clustering
                    var fallback = RunSegmentClusteringFallback(samples, whisperSegments, settings, progress, cancellationToken);
                    fallback.DiagnosticNote = $"Segmentation fallback used ({ex.Message}).";
                    return fallback;
                }
            }

            return RunSegmentClusteringFallback(samples, whisperSegments, settings, progress, cancellationToken);
        }, cancellationToken);
    }

    private DiarizationResult RunPyannotePipeline(
        float[] samples,
        AppSettings settings,
        IProgress<(double Percent, string Stage)>? progress,
        CancellationToken cancellationToken)
    {
        var config = new OfflineSpeakerDiarizationConfig();
        config.Segmentation.Pyannote.Model = settings.SegmentationModelPath;
        config.Segmentation.Pyannote.WindowShiftRatio = 0.1f;
        config.Segmentation.NumThreads = Math.Max(1, settings.OnnxThreads);
        config.Segmentation.Provider = string.IsNullOrWhiteSpace(settings.OnnxProvider) ? "cpu" : settings.OnnxProvider;
        config.Segmentation.Debug = 0;

        config.Embedding.Model = settings.EmbeddingModelPath;
        config.Embedding.NumThreads = Math.Max(1, settings.OnnxThreads);
        config.Embedding.Provider = string.IsNullOrWhiteSpace(settings.OnnxProvider) ? "cpu" : settings.OnnxProvider;
        config.Embedding.Debug = 0;

        config.Clustering.NumClusters = settings.ExpectedSpeakerCount > 0 ? settings.ExpectedSpeakerCount : -1;
        config.Clustering.Threshold = settings.DiarizationClusterThreshold;
        config.MinDurationOn = 0.3f;
        config.MinDurationOff = 0.5f;

        progress?.Report((10, "Running speaker diarization…"));
        using var diarizer = new OfflineSpeakerDiarization(config);

        OfflineSpeakerDiarizationProgressCallback cb = (processed, total, _) =>
        {
            if (cancellationToken.IsCancellationRequested) return 1;
            if (total > 0)
            {
                var pct = 10.0 + (70.0 * processed / total);
                progress?.Report((pct, $"Analyzing speakers… {processed}/{total}"));
            }
            return 0;
        };

        var rawSegments = diarizer.ProcessWithCallback(samples, cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        cancellationToken.ThrowIfCancellationRequested();

        var intervals = rawSegments
            .Select(s => new DiarizationInterval
            {
                Start = TimeSpan.FromSeconds(Math.Max(0, s.Start)),
                End = TimeSpan.FromSeconds(Math.Max(s.Start, s.End)),
                SpeakerId = s.Speaker
            })
            .ToList();

        progress?.Report((84, "Matching voice profiles…"));
        var clusterEmbeddings = ComputeClusterEmbeddings(samples, intervals, settings, cancellationToken);

        progress?.Report((100, "Diarization complete"));
        return new DiarizationResult
        {
            Intervals = intervals,
            ClusterEmbeddings = clusterEmbeddings,
            UsedFallbackClustering = false
        };
    }

    private DiarizationResult RunSegmentClusteringFallback(
        float[] samples,
        IReadOnlyList<TranscriptSegment> whisperSegments,
        AppSettings settings,
        IProgress<(double Percent, string Stage)>? progress,
        CancellationToken cancellationToken)
    {
        if (whisperSegments.Count == 0)
        {
            return new DiarizationResult { UsedFallbackClustering = true, DiagnosticNote = "No segments to cluster." };
        }

        progress?.Report((20, "Extracting speaker embeddings…"));
        using var extractor = CreateExtractor(settings);

        var embeddings = new List<float[]>();
        var validSegments = new List<TranscriptSegment>();

        for (var i = 0; i < whisperSegments.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var seg = whisperSegments[i];
            var slice = SliceSamples(samples, seg.Start.TotalSeconds, seg.End.TotalSeconds);
            if (slice.Length < TargetSampleRate / 3)
            {
                embeddings.Add([]);
                validSegments.Add(seg);
                continue;
            }

            var emb = ComputeChunkedAverageEmbedding(extractor, slice);
            embeddings.Add(emb);
            validSegments.Add(seg);

            var pct = 20.0 + (65.0 * (i + 1) / whisperSegments.Count);
            progress?.Report((pct, $"Analyzing segment {i + 1}/{whisperSegments.Count}…"));
        }

        var nonEmptyIndices = embeddings
            .Select((e, idx) => (e, idx))
            .Where(x => x.e.Length > 0)
            .ToList();

        if (nonEmptyIndices.Count == 0)
        {
            return new DiarizationResult { UsedFallbackClustering = true, DiagnosticNote = "Segments too short for embeddings." };
        }

        var clustered = SpeakerAlignmentEngine.ClusterEmbeddings(
            nonEmptyIndices.Select(x => x.e).ToList(),
            settings.DiarizationClusterThreshold,
            settings.ExpectedSpeakerCount);

        var intervals = new List<DiarizationInterval>();
        var clusterEmbLists = new Dictionary<int, List<float[]>>();

        for (var k = 0; k < nonEmptyIndices.Count; k++)
        {
            var segIdx = nonEmptyIndices[k].idx;
            var seg = validSegments[segIdx];
            var spkId = clustered[k];

            intervals.Add(new DiarizationInterval
            {
                Start = seg.Start,
                End = seg.End,
                SpeakerId = spkId
            });

            if (!clusterEmbLists.TryGetValue(spkId, out var list))
            {
                list = [];
                clusterEmbLists[spkId] = list;
            }
            list.Add(nonEmptyIndices[k].e);
        }

        var clusterCentroids = clusterEmbLists.ToDictionary(
            kv => kv.Key,
            kv => AverageNormalizedVectors(kv.Value));

        progress?.Report((100, "Speaker clustering complete"));
        return new DiarizationResult
        {
            Intervals = intervals,
            ClusterEmbeddings = clusterCentroids,
            UsedFallbackClustering = true
        };
    }

    private Dictionary<int, float[]> ComputeClusterEmbeddings(
        float[] samples,
        List<DiarizationInterval> intervals,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, float[]>();
        using var extractor = CreateExtractor(settings);

        foreach (var group in intervals.GroupBy(i => i.SpeakerId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var collected = new List<float[]>();
            double accumulatedSec = 0;

            foreach (var iv in group.OrderByDescending(i => (i.End - i.Start).TotalSeconds))
            {
                var dur = (iv.End - iv.Start).TotalSeconds;
                if (dur < 0.4) continue;

                var slice = SliceSamples(samples, iv.Start.TotalSeconds, iv.End.TotalSeconds);
                if (slice.Length < TargetSampleRate / 3) continue;

                var emb = ComputeChunkedAverageEmbedding(extractor, slice);
                if (emb.Length > 0)
                {
                    collected.Add(emb);
                    accumulatedSec += dur;
                }

                if (accumulatedSec >= MaxClusterAudioSeconds) break;
            }

            if (collected.Count > 0)
            {
                result[group.Key] = AverageNormalizedVectors(collected);
            }
        }

        return result;
    }

    public Task<float[]> ExtractEmbeddingFromFileAsync(
        string audioFilePath,
        AppSettings settings,
        double? startSeconds = null,
        double? endSeconds = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanExtractEmbeddings(settings))
            {
                throw new FileNotFoundException(
                    $"Speaker embedding model not found at '{settings.EmbeddingModelPath}'. Download it in Settings → Voice Profiles.",
                    settings.EmbeddingModelPath);
            }

            var raw = _decoder.DecodeToMono16k(audioFilePath, settings.FfmpegPath);
            var clean = SanitizeSamples(raw);

            float[] slice = startSeconds.HasValue && endSeconds.HasValue
                ? SliceSamples(clean, startSeconds.Value, endSeconds.Value)
                : clean;

            if (slice.Length < TargetSampleRate / 2)
            {
                throw new InvalidOperationException("Reference audio clip must contain at least 0.5 seconds of audio.");
            }

            using var extractor = CreateExtractor(settings);
            var emb = ComputeChunkedAverageEmbedding(extractor, slice);
            if (emb.Length == 0)
            {
                throw new InvalidOperationException("Failed to extract speaker embedding from the provided audio.");
            }
            return emb;
        }, cancellationToken);
    }

    public Task<float[]> ExtractEmbeddingForSegmentsAsync(
        string audioFilePath,
        IEnumerable<(double Start, double End)> timeRanges,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanExtractEmbeddings(settings))
            {
                throw new FileNotFoundException(
                    $"Speaker embedding model not found at '{settings.EmbeddingModelPath}'.",
                    settings.EmbeddingModelPath);
            }

            var clean = SanitizeSamples(_decoder.DecodeToMono16k(audioFilePath, settings.FfmpegPath));
            using var extractor = CreateExtractor(settings);
            var vectors = new List<float[]>();
            double totalSec = 0;

            foreach (var (s, e) in timeRanges.OrderByDescending(r => r.End - r.Start))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var slice = SliceSamples(clean, s, e);
                if (slice.Length < TargetSampleRate / 2) continue;
                var vec = ComputeChunkedAverageEmbedding(extractor, slice);
                if (vec.Length > 0)
                {
                    vectors.Add(vec);
                    totalSec += (e - s);
                }
                if (totalSec >= MaxClusterAudioSeconds) break;
            }

            if (vectors.Count == 0)
            {
                throw new InvalidOperationException("No sufficiently long segments found to enroll voice profile.");
            }

            return AverageNormalizedVectors(vectors);
        }, cancellationToken);
    }

    private static SpeakerEmbeddingExtractor CreateExtractor(AppSettings settings)
    {
        var config = new SpeakerEmbeddingExtractorConfig
        {
            Model = settings.EmbeddingModelPath,
            NumThreads = Math.Max(1, settings.OnnxThreads),
            Provider = string.IsNullOrWhiteSpace(settings.OnnxProvider) ? "cpu" : settings.OnnxProvider,
            Debug = 0
        };
        return new SpeakerEmbeddingExtractor(config);
    }

    private static float[] ComputeChunkedAverageEmbedding(SpeakerEmbeddingExtractor extractor, float[] samples)
    {
        if (samples.Length <= MaxChunkSamples)
        {
            return ComputeSingleEmbedding(extractor, samples);
        }

        var vectors = new List<float[]>();
        for (var offset = 0; offset < samples.Length; offset += MaxChunkSamples)
        {
            var len = Math.Min(MaxChunkSamples, samples.Length - offset);
            if (len < TargetSampleRate / 2) break;
            var chunk = new float[len];
            Array.Copy(samples, offset, chunk, 0, len);
            var vec = ComputeSingleEmbedding(extractor, chunk);
            if (vec.Length > 0) vectors.Add(vec);
            if (vectors.Count >= 6) break;
        }
        return AverageNormalizedVectors(vectors);
    }

    private static float[] ComputeSingleEmbedding(SpeakerEmbeddingExtractor extractor, float[] samples)
    {
        using var stream = extractor.CreateStream();
        stream.AcceptWaveform(TargetSampleRate, samples);
        stream.InputFinished();
        if (!extractor.IsReady(stream))
        {
            return [];
        }
        var raw = extractor.Compute(stream);
        return VoiceProfileStore.NormalizeL2(raw);
    }

    private static float[] SliceSamples(float[] samples, double startSec, double endSec)
    {
        var startIdx = Math.Clamp((int)(Math.Max(0, startSec) * TargetSampleRate), 0, samples.Length);
        var endIdx = Math.Clamp((int)(Math.Max(startSec, endSec) * TargetSampleRate), startIdx, samples.Length);
        var len = endIdx - startIdx;
        if (len <= 0) return [];
        var slice = new float[len];
        Array.Copy(samples, startIdx, slice, 0, len);
        return slice;
    }

    private static float[] AverageNormalizedVectors(IReadOnlyList<float[]> vectors)
    {
        if (vectors.Count == 0) return [];
        var dim = vectors[0].Length;
        if (dim == 0) return [];

        var sum = new double[dim];
        var count = 0;
        foreach (var v in vectors)
        {
            if (v.Length != dim) continue;
            var n = VoiceProfileStore.NormalizeL2(v);
            for (var i = 0; i < dim; i++) sum[i] += n[i];
            count++;
        }

        if (count == 0) return [];
        var avg = new float[dim];
        for (var i = 0; i < dim; i++) avg[i] = (float)(sum[i] / count);
        return VoiceProfileStore.NormalizeL2(avg);
    }
}
