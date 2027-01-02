using System.Globalization;
using System.Text.RegularExpressions;

namespace DOpusWhisper.Core.Services;

public static class SpeakerColorPalette
{
    public static readonly string[] Palette =
    [
        "#3B82F6", // Blue
        "#F59E0B", // Amber
        "#10B981", // Emerald
        "#EC4899", // Pink
        "#8B5CF6", // Violet
        "#06B6D4", // Cyan
        "#EF4444", // Red
        "#84CC16", // Lime
        "#F97316", // Orange
        "#14B8A6", // Teal
        "#6366F1", // Indigo
        "#D946EF"  // Fuchsia
    ];

    public static readonly string[] Swatches =
    [
        "#3B82F6", "#F59E0B", "#10B981", "#EC4899", "#8B5CF6", "#06B6D4", "#EF4444", "#84CC16",
        "#F97316", "#14B8A6", "#6366F1", "#D946EF", "#2563EB", "#0EA5E9", "#22C55E", "#EAB308",
        "#FB7185", "#A855F7", "#38BDF8", "#4ADE80", "#FACC15", "#FB923C", "#F43F5E", "#94A3B8"
    ];

    private static readonly Regex GenericSpeakerRegex = new(@"^Speaker\s+(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryParseRgb(string? hex, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(hex)) return false;

        var s = hex.Trim();
        if (s.StartsWith('#')) s = s[1..];

        if (s.Length == 3)
        {
            var rStr = new string(s[0], 2);
            var gStr = new string(s[1], 2);
            var bStr = new string(s[2], 2);
            return byte.TryParse(rStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
                   byte.TryParse(gStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
                   byte.TryParse(bStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
        }

        if (s.Length == 6)
        {
            return byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
                   byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
                   byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
        }

        return false;
    }

    public static string? NormalizeHex(string? hex)
    {
        return TryParseRgb(hex, out var r, out var g, out var b)
            ? $"#{r:X2}{g:X2}{b:X2}"
            : null;
    }

    public static double PerceptualDistance(string hexA, string hexB)
    {
        if (!TryParseRgb(hexA, out var r1, out var g1, out var b1) ||
            !TryParseRgb(hexB, out var r2, out var g2, out var b2))
        {
            return 0;
        }

        double dr = r1 - r2;
        double dg = g1 - g2;
        double db = b1 - b2;
        return Math.Sqrt(2 * dr * dr + 4 * dg * dg + 3 * db * db);
    }

    public static bool IsLightColor(string? hex)
    {
        if (!TryParseRgb(hex, out var r, out var g, out var b)) return false;
        return (0.299 * r + 0.587 * g + 0.114 * b) > 175.0;
    }

    public static string PickContrastingColor(IReadOnlyList<string> existingColorHexes)
    {
        var valid = existingColorHexes
            .Select(NormalizeHex)
            .Where(c => c is not null)
            .Select(c => c!)
            .ToList();

        if (valid.Count == 0)
        {
            return Palette[0];
        }

        var previous = valid[^1];
        var used = new HashSet<string>(valid, StringComparer.OrdinalIgnoreCase);

        var candidates = Palette.Where(c => !used.Contains(c)).ToList();
        if (candidates.Count == 0)
        {
            candidates = Palette.Where(c => !string.Equals(c, previous, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        string best = candidates[0];
        double bestScore = double.NegativeInfinity;

        foreach (var candidate in candidates)
        {
            var distPrev = PerceptualDistance(candidate, previous);
            var minDistAll = valid.Min(e => PerceptualDistance(candidate, e));
            var score = distPrev * 0.65 + minDistAll * 0.35;
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    public static string GetFallbackColorForLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return Palette[0];

        var match = GenericSpeakerRegex.Match(label.Trim());
        if (match.Success && int.TryParse(match.Groups[1].Value, out var n) && n >= 1)
        {
            return Palette[(n - 1) % Palette.Length];
        }

        var hash = Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(label.Trim()));
        return Palette[hash % Palette.Length];
    }
}
