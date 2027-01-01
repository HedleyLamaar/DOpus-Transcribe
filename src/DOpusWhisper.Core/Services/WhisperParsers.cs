using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public static partial class WhisperProgressParser
{
    [GeneratedRegex(@"progress\s*=\s*(\d{1,3})\s*%", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ProgressRegex();

    [GeneratedRegex(@"(CUDA\d+|CPU|Vulkan\d+|Metal|OpenCL)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DeviceRegex();

    public static bool TryParseProgress(string line, out int percent)
    {
        percent = 0;
        if (string.IsNullOrWhiteSpace(line)) return false;

        var match = ProgressRegex().Match(line);
        if (!match.Success) return false;

        if (int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            percent = Math.Clamp(parsed, 0, 100);
            return true;
        }
        return false;
    }

    public static string? TryParseComputeDevice(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        if (!line.Contains("using", StringComparison.OrdinalIgnoreCase) &&
            !line.Contains("device", StringComparison.OrdinalIgnoreCase) &&
            !line.Contains("backend", StringComparison.OrdinalIgnoreCase) &&
            !line.Contains("found", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var match = DeviceRegex().Match(line);
        if (match.Success)
        {
            return match.Groups[1].Value.ToUpperInvariant();
        }
        return null;
    }
}

public static class WhisperJsonParser
{
    public static List<TranscriptSegment> ParseFile(string jsonPath)
    {
        var json = File.ReadAllText(jsonPath);
        return Parse(json);
    }

    public static List<TranscriptSegment> Parse(string json)
    {
        var segments = new List<TranscriptSegment>();
        if (string.IsNullOrWhiteSpace(json)) return segments;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // whisper-cli -oj produces { "transcription": [ { "timestamps": {...}, "offsets": {"from": ms, "to": ms}, "text": "..." } ] }
        if (root.TryGetProperty("transcription", out var transArray) && transArray.ValueKind == JsonValueKind.Array)
        {
            var idx = 0;
            foreach (var item in transArray.EnumerateArray())
            {
                var text = item.TryGetProperty("text", out var textProp) ? textProp.GetString()?.Trim() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(text)) continue;

                TimeSpan start = TimeSpan.Zero;
                TimeSpan end = TimeSpan.Zero;

                if (item.TryGetProperty("offsets", out var offsets) && offsets.ValueKind == JsonValueKind.Object)
                {
                    if (offsets.TryGetProperty("from", out var fromMs) && fromMs.TryGetInt64(out var fromVal))
                        start = TimeSpan.FromMilliseconds(Math.Max(0, fromVal));
                    if (offsets.TryGetProperty("to", out var toMs) && toMs.TryGetInt64(out var toVal))
                        end = TimeSpan.FromMilliseconds(Math.Max(0, toVal));
                }
                else if (item.TryGetProperty("timestamps", out var timestamps) && timestamps.ValueKind == JsonValueKind.Object)
                {
                    if (timestamps.TryGetProperty("from", out var fromStr))
                        start = ParseTimestampString(fromStr.GetString());
                    if (timestamps.TryGetProperty("to", out var toStr))
                        end = ParseTimestampString(toStr.GetString());
                }

                if (end < start) end = start;
                segments.Add(new TranscriptSegment
                {
                    Index = idx++,
                    Start = start,
                    End = end,
                    Text = text
                });
            }
            return segments;
        }

        // whisper-server verbose_json produces { "segments": [ { "start": sec, "end": sec, "text": "..." } ] }
        if (root.TryGetProperty("segments", out var segArray) && segArray.ValueKind == JsonValueKind.Array)
        {
            var idx = 0;
            foreach (var item in segArray.EnumerateArray())
            {
                var text = item.TryGetProperty("text", out var textProp) ? textProp.GetString()?.Trim() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(text)) continue;

                var startSec = item.TryGetProperty("start", out var s) && s.TryGetDouble(out var sv) ? Math.Max(0, sv) : 0;
                var endSec = item.TryGetProperty("end", out var e) && e.TryGetDouble(out var ev) ? Math.Max(startSec, ev) : startSec;

                segments.Add(new TranscriptSegment
                {
                    Index = idx++,
                    Start = TimeSpan.FromSeconds(startSec),
                    End = TimeSpan.FromSeconds(endSec),
                    Text = text
                });
            }
            return segments;
        }

        // Fallback plain { "text": "..." }
        if (root.TryGetProperty("text", out var plainText))
        {
            var t = plainText.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(t))
            {
                segments.Add(new TranscriptSegment
                {
                    Index = 0,
                    Start = TimeSpan.Zero,
                    End = TimeSpan.Zero,
                    Text = t
                });
            }
        }

        return segments;
    }

    public static TimeSpan ParseTimestampString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return TimeSpan.Zero;
        var normalized = raw.Trim().Replace(',', '.');
        if (TimeSpan.TryParse(normalized, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed < TimeSpan.Zero ? TimeSpan.Zero : parsed;
        }
        return TimeSpan.Zero;
    }
}
