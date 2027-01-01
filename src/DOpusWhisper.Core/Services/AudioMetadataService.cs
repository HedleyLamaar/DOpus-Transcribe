using System.Buffers.Binary;
using System.Text;

namespace DOpusWhisper.Core.Services;

public sealed record AudioFileMetadata(
    DateTime CreatedAt,
    long FileSizeBytes,
    TimeSpan Duration);

public static class AudioMetadataService
{
    public static AudioFileMetadata ReadMetadata(string filePath)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists)
        {
            return new AudioFileMetadata(default, 0, TimeSpan.Zero);
        }

        var created = fi.CreationTime;
        var size = fi.Length;
        var duration = TryReadDurationWithTagLib(filePath);

        if (duration <= TimeSpan.Zero && string.Equals(fi.Extension, ".wav", StringComparison.OrdinalIgnoreCase))
        {
            duration = TryReadWavDuration(filePath);
        }

        return new AudioFileMetadata(created, size, duration);
    }

    private static TimeSpan TryReadDurationWithTagLib(string filePath)
    {
        try
        {
            using var tagFile = TagLib.File.Create(filePath);
            var dur = tagFile.Properties?.Duration ?? TimeSpan.Zero;
            return dur > TimeSpan.Zero ? dur : TimeSpan.Zero;
        }
        catch
        {
            return TimeSpan.Zero;
        }
    }

    public static TimeSpan TryReadWavDuration(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> header = stackalloc byte[12];
            if (fs.Read(header) < 12) return TimeSpan.Zero;
            if (Encoding.ASCII.GetString(header[0..4]) != "RIFF" ||
                Encoding.ASCII.GetString(header[8..12]) != "WAVE")
            {
                return TimeSpan.Zero;
            }

            uint byteRate = 0;
            uint dataSize = 0;
            Span<byte> chunkHeader = stackalloc byte[8];

            while (fs.Position + 8 <= fs.Length)
            {
                if (fs.Read(chunkHeader) < 8) break;
                var chunkId = Encoding.ASCII.GetString(chunkHeader[0..4]);
                var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..8]);

                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    var fmt = new byte[Math.Min(chunkSize, 40)];
                    if (fs.Read(fmt) >= 12)
                    {
                        byteRate = BinaryPrimitives.ReadUInt32LittleEndian(fmt.AsSpan(8, 4));
                    }
                    if (chunkSize > fmt.Length)
                    {
                        fs.Seek(chunkSize - fmt.Length, SeekOrigin.Current);
                    }
                }
                else if (chunkId == "data")
                {
                    dataSize = chunkSize;
                    break;
                }
                else
                {
                    fs.Seek(chunkSize, SeekOrigin.Current);
                }

                // RIFF chunks are word-aligned
                if ((chunkSize & 1) == 1 && fs.Position < fs.Length)
                {
                    fs.Seek(1, SeekOrigin.Current);
                }
            }

            if (byteRate > 0 && dataSize > 0)
            {
                return TimeSpan.FromSeconds((double)dataSize / byteRate);
            }
        }
        catch
        {
            // safe fallback
        }
        return TimeSpan.Zero;
    }
}
