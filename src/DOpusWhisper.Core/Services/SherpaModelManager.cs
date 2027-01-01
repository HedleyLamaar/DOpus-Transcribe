using DOpusWhisper.Core.Models;
using SharpCompress.Readers;

namespace DOpusWhisper.Core.Services;

public sealed class SherpaModelManager
{
    public const string SegmentationArchiveUrl =
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-segmentation-models/sherpa-onnx-pyannote-segmentation-3-0.tar.bz2";

    public const string EmbeddingModelUrl =
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/wespeaker_en_voxceleb_resnet34_LM.onnx";

    private readonly HttpClient _http;

    public SherpaModelManager(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
    }

    public async Task DownloadModelsAsync(
        AppSettings settings,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var modelsDir = Path.GetDirectoryName(settings.EmbeddingModelPath);
        if (string.IsNullOrWhiteSpace(modelsDir))
        {
            modelsDir = AppSettings.SherpaModelsDirectory;
        }
        Directory.CreateDirectory(modelsDir);

        // 1. Segmentation model (.tar.bz2 containing model.onnx)
        if (!File.Exists(settings.SegmentationModelPath))
        {
            var segDir = Path.GetDirectoryName(settings.SegmentationModelPath)
                ?? Path.Combine(modelsDir, "pyannote-segmentation-3-0");
            Directory.CreateDirectory(segDir);

            var tmpArchive = Path.Combine(AppSettings.TempRootDirectory, $"seg_{Guid.NewGuid():N}.tar.bz2");
            Directory.CreateDirectory(Path.GetDirectoryName(tmpArchive)!);

            try
            {
                await DownloadFileAsync(
                    SegmentationArchiveUrl,
                    tmpArchive,
                    "Downloading segmentation model (~7 MB)…",
                    0,
                    30,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                progress?.Report((32, "Extracting segmentation model…"));
                await Task.Run(() => ExtractSegmentationOnnx(tmpArchive, settings.SegmentationModelPath), cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                if (File.Exists(tmpArchive))
                {
                    try { File.Delete(tmpArchive); } catch { }
                }
            }
        }

        // 2. Speaker embedding model (.onnx)
        if (!File.Exists(settings.EmbeddingModelPath))
        {
            var embDir = Path.GetDirectoryName(settings.EmbeddingModelPath) ?? modelsDir;
            Directory.CreateDirectory(embDir);

            await DownloadFileAsync(
                EmbeddingModelUrl,
                settings.EmbeddingModelPath,
                "Downloading voice embedding model (~26 MB)…",
                35,
                98,
                progress,
                cancellationToken).ConfigureAwait(false);
        }

        progress?.Report((100, "Diarization models ready."));
    }

    private async Task DownloadFileAsync(
        string url,
        string targetPath,
        string label,
        double startPct,
        double endPct,
        IProgress<(double Percent, string Status)>? progress,
        CancellationToken cancellationToken)
    {
        var tmpPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1;
            await using var src = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await src.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    downloaded += read;
                    if (totalBytes > 0)
                    {
                        var frac = Math.Clamp((double)downloaded / totalBytes, 0, 1);
                        var pct = startPct + (endPct - startPct) * frac;
                        progress?.Report((pct, $"{label} {downloaded / (1024.0 * 1024.0):0.1}/{totalBytes / (1024.0 * 1024.0):0.1} MB"));
                    }
                }
            }

            File.Move(tmpPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
        }
    }

    private static void ExtractSegmentationOnnx(string tarBz2Path, string destinationOnnxPath)
    {
        var destDir = Path.GetDirectoryName(destinationOnnxPath);
        if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

        var tmpPath = $"{destinationOnnxPath}.{Guid.NewGuid():N}.tmp";
        var found = false;

        try
        {
            using var fs = File.OpenRead(tarBz2Path);
            using var reader = ReaderFactory.Open(fs);
            while (reader.MoveToNextEntry())
            {
                if (reader.Entry.IsDirectory) continue;
                var key = reader.Entry.Key ?? string.Empty;
                if (key.EndsWith("model.onnx", StringComparison.OrdinalIgnoreCase))
                {
                    using var entryStream = reader.OpenEntryStream();
                    using var outStream = File.Create(tmpPath);
                    entryStream.CopyTo(outStream);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                throw new InvalidDataException("Downloaded segmentation archive did not contain model.onnx.");
            }

            File.Move(tmpPath, destinationOnnxPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
        }
    }
}
