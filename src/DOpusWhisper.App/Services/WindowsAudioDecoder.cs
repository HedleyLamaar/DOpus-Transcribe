using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DOpusWhisper.App.Services;

public sealed class WindowsAudioDecoder : IAudioSampleDecoder
{
    public float[] DecodeToMono16k(string filePath, string? ffmpegPath = null)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Audio file not found: '{filePath}'", filePath);
        }

        string? tempWav = null;
        try
        {
            return DecodeCore(filePath);
        }
        catch when (!MediaFormatSupport.IsNativeSupported(filePath))
        {
            var detected = MediaFormatSupport.DetectFfmpeg(ffmpegPath);
            if (detected is null) throw;

            var tmpDir = Path.Combine(AppSettings.TempRootDirectory, "decode");
            Directory.CreateDirectory(tmpDir);
            tempWav = Path.Combine(tmpDir, $"{Guid.NewGuid():N}.wav");
            MediaFormatSupport.TranscodeToTempWavAsync(filePath, tempWav, detected).GetAwaiter().GetResult();
            return DecodeCore(tempWav);
        }
        finally
        {
            if (tempWav is not null && File.Exists(tempWav))
            {
                try { File.Delete(tempWav); } catch { }
            }
        }
    }

    private static float[] DecodeCore(string filePath)
    {
        using var reader = OpenReader(filePath);
        var sampleProvider = reader.ToSampleProvider();

        // Convert multi-channel to mono
        if (sampleProvider.WaveFormat.Channels > 1)
        {
            sampleProvider = sampleProvider.WaveFormat.Channels == 2
                ? new StereoToMonoSampleProvider(sampleProvider) { LeftVolume = 0.5f, RightVolume = 0.5f }
                : new MultiplexingSampleProvider(new[] { sampleProvider }, 1);
        }

        // Resample to 16 kHz mono float
        if (sampleProvider.WaveFormat.SampleRate != SherpaDiarizationService.TargetSampleRate)
        {
            sampleProvider = new WdlResamplingSampleProvider(sampleProvider, SherpaDiarizationService.TargetSampleRate);
        }

        var buffer = new float[16384];
        var output = new List<float>(SherpaDiarizationService.TargetSampleRate * 30);
        int read;
        while ((read = sampleProvider.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                output.Add(buffer[i]);
            }
        }

        return SherpaDiarizationService.SanitizeSamples(output.ToArray());
    }

    public static WaveStream OpenReader(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".wav" => new WaveFileReader(filePath),
            ".ogg" => new VorbisWaveReader(filePath),
            _ => new MediaFoundationReader(filePath)
        };
    }
}
