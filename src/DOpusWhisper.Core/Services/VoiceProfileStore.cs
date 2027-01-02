using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed record VoiceMatchResult(VoiceProfile Profile, float Similarity);

public sealed class VoiceProfileStore
{
    private readonly object _lock = new();
    private List<VoiceProfile> _profiles = [];

    public string ProfilesPath { get; }

    public VoiceProfileStore(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppSettings.AppDataDirectory;
        ProfilesPath = Path.Combine(dir, "profiles.json");
        Load();
    }

    public IReadOnlyList<VoiceProfile> GetAll()
    {
        lock (_lock)
        {
            return _profiles.ToList();
        }
    }

    public IReadOnlyList<VoiceProfile> GetAllOrderedByRecent()
    {
        lock (_lock)
        {
            return _profiles
                .OrderByDescending(p => p.LastAssignedAt ?? p.UpdatedAt)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public bool MarkAssigned(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        lock (_lock)
        {
            var profile = _profiles.FirstOrDefault(p =>
                string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (profile is null) return false;
            profile.LastAssignedAt = DateTime.Now;
            AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
            return true;
        }
    }

    public VoiceProfile? GetById(string id)
    {
        lock (_lock)
        {
            return _profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public VoiceProfile? GetByName(string name)
    {
        lock (_lock)
        {
            return _profiles.FirstOrDefault(p => string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }

    public string? GetColorForSpeaker(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        lock (_lock)
        {
            var profile = _profiles.FirstOrDefault(p =>
                string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            return profile is null ? null : SpeakerColorPalette.NormalizeHex(profile.ColorHex);
        }
    }

    public bool SetColor(string profileId, string colorHex)
    {
        var normalized = SpeakerColorPalette.NormalizeHex(colorHex)
            ?? throw new ArgumentException($"Invalid hex color '{colorHex}'.", nameof(colorHex));
        lock (_lock)
        {
            var profile = _profiles.FirstOrDefault(p => p.Id == profileId);
            if (profile is null) return false;
            profile.ColorHex = normalized;
            AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
            return true;
        }
    }

    public void Load()
    {
        lock (_lock)
        {
            _profiles = AtomicFileHelper.ReadJsonOrDefault<List<VoiceProfile>>(ProfilesPath) ?? [];
            var assignedColors = new List<string>();
            var backfilled = false;
            foreach (var p in _profiles.OrderBy(x => x.CreatedAt))
            {
                RecomputeCentroid(p);
                var existing = SpeakerColorPalette.NormalizeHex(p.ColorHex);
                if (existing is null)
                {
                    existing = SpeakerColorPalette.PickContrastingColor(assignedColors);
                    p.ColorHex = existing;
                    backfilled = true;
                }
                else
                {
                    p.ColorHex = existing;
                }
                assignedColors.Add(existing);
            }

            if (backfilled)
            {
                AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
            }
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
        }
    }

    public VoiceProfile AddOrAppendSample(
        string name,
        float[] rawEmbedding,
        string sourceAudioPath,
        double? startSeconds = null,
        double? endSeconds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (rawEmbedding.Length == 0)
        {
            throw new ArgumentException("Embedding vector cannot be empty.", nameof(rawEmbedding));
        }

        var normalized = NormalizeL2(rawEmbedding);
        lock (_lock)
        {
            var trimmedName = name.Trim();
            var profile = _profiles.FirstOrDefault(p =>
                string.Equals(p.Name.Trim(), trimmedName, StringComparison.OrdinalIgnoreCase));

            if (profile is null)
            {
                var existingColors = _profiles
                    .OrderBy(p => p.CreatedAt)
                    .Select(p => p.ColorHex)
                    .ToList();

                profile = new VoiceProfile
                {
                    Name = trimmedName,
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now,
                    ColorHex = SpeakerColorPalette.PickContrastingColor(existingColors)
                };
                _profiles.Add(profile);
            }
            else if (SpeakerColorPalette.NormalizeHex(profile.ColorHex) is null)
            {
                var existingColors = _profiles
                    .Where(p => p != profile)
                    .OrderBy(p => p.CreatedAt)
                    .Select(p => p.ColorHex)
                    .ToList();
                profile.ColorHex = SpeakerColorPalette.PickContrastingColor(existingColors);
            }

            if (profile.Samples.Count > 0 && profile.Samples[0].Embedding.Length != normalized.Length)
            {
                throw new InvalidOperationException(
                    $"Embedding dimension mismatch for profile '{profile.Name}': expected {profile.Samples[0].Embedding.Length}, got {normalized.Length}. Was the embedding model changed?");
            }

            profile.Samples.Add(new VoiceProfileSample
            {
                SourceAudioPath = sourceAudioPath,
                AddedAt = DateTime.Now,
                StartSeconds = startSeconds,
                EndSeconds = endSeconds,
                Embedding = normalized
            });
            profile.UpdatedAt = DateTime.Now;
            profile.LastAssignedAt = DateTime.Now;
            RecomputeCentroid(profile);
            AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
            return profile;
        }
    }

    public bool Rename(string profileId, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        lock (_lock)
        {
            var profile = _profiles.FirstOrDefault(p => p.Id == profileId);
            if (profile is null) return false;
            profile.Name = newName.Trim();
            profile.UpdatedAt = DateTime.Now;
            AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
            return true;
        }
    }

    public bool Delete(string profileId)
    {
        lock (_lock)
        {
            var removed = _profiles.RemoveAll(p => p.Id == profileId) > 0;
            if (removed)
            {
                AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
            }
            return removed;
        }
    }

    public bool RemoveSample(string profileId, string sampleId)
    {
        lock (_lock)
        {
            var profile = _profiles.FirstOrDefault(p => p.Id == profileId);
            if (profile is null) return false;
            var removed = profile.Samples.RemoveAll(s => s.Id == sampleId) > 0;
            if (removed)
            {
                if (profile.Samples.Count == 0)
                {
                    _profiles.Remove(profile);
                }
                else
                {
                    profile.UpdatedAt = DateTime.Now;
                    RecomputeCentroid(profile);
                }
                AtomicFileHelper.WriteJsonAtomic(ProfilesPath, _profiles);
            }
            return removed;
        }
    }

    public VoiceMatchResult? FindBestMatch(float[] embedding, float threshold, ISet<string>? excludedProfileIds = null)
    {
        if (embedding.Length == 0) return null;
        var norm = NormalizeL2(embedding);

        lock (_lock)
        {
            VoiceProfile? best = null;
            float bestSim = float.NegativeInfinity;

            foreach (var profile in _profiles)
            {
                if (excludedProfileIds is not null && excludedProfileIds.Contains(profile.Id))
                    continue;
                if (profile.CentroidEmbedding.Length != norm.Length)
                    continue;

                var sim = CosineSimilarity(norm, profile.CentroidEmbedding);
                if (sim >= threshold && sim > bestSim)
                {
                    bestSim = sim;
                    best = profile;
                }
            }

            return best is null ? null : new VoiceMatchResult(best, bestSim);
        }
    }

    public static void RecomputeCentroid(VoiceProfile profile)
    {
        if (profile.Samples.Count == 0)
        {
            profile.CentroidEmbedding = [];
            return;
        }

        var dim = profile.Samples[0].Embedding.Length;
        if (dim == 0)
        {
            profile.CentroidEmbedding = [];
            return;
        }

        var sum = new double[dim];
        var validCount = 0;
        foreach (var sample in profile.Samples)
        {
            if (sample.Embedding.Length != dim) continue;
            var norm = NormalizeL2(sample.Embedding);
            for (var i = 0; i < dim; i++)
            {
                sum[i] += norm[i];
            }
            validCount++;
        }

        if (validCount == 0)
        {
            profile.CentroidEmbedding = [];
            return;
        }

        var avg = new float[dim];
        for (var i = 0; i < dim; i++)
        {
            avg[i] = (float)(sum[i] / validCount);
        }
        profile.CentroidEmbedding = NormalizeL2(avg);
    }

    public static float[] NormalizeL2(float[] vector)
    {
        double sumSq = 0;
        for (var i = 0; i < vector.Length; i++)
        {
            double v = float.IsFinite(vector[i]) ? vector[i] : 0.0;
            sumSq += v * v;
        }

        var norm = Math.Sqrt(sumSq);
        var result = new float[vector.Length];
        if (norm < 1e-12) return result;

        for (var i = 0; i < vector.Length; i++)
        {
            double v = float.IsFinite(vector[i]) ? vector[i] : 0.0;
            result[i] = (float)(v / norm);
        }
        return result;
    }

    public static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0f;
        double dot = 0;
        double magA = 0;
        double magB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            double av = float.IsFinite(a[i]) ? a[i] : 0.0;
            double bv = float.IsFinite(b[i]) ? b[i] : 0.0;
            dot += av * bv;
            magA += av * av;
            magB += bv * bv;
        }
        var denom = Math.Sqrt(magA) * Math.Sqrt(magB);
        return denom < 1e-12 ? 0f : (float)(dot / denom);
    }
}
