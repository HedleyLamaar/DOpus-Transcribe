using System.Text.Json.Serialization;

namespace DOpusWhisper.Core.Models;

public sealed class WatchedFolderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Path { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool Recursive { get; set; } = false;
    public WatchedArrivalMode ArrivalMode { get; set; } = WatchedArrivalMode.ManualTriage;
    public int SettleDelayMs { get; set; } = 1500;
    public PostProcessAction PostProcessAction { get; set; } = PostProcessAction.Keep;
}

public sealed class AppSettings
{
    // Whisper CLI / Server & Model Paths (read-only Program Files install)
    public string WhisperCliPath { get; set; } = @"C:\Program Files\whisper\whisper-cli.exe";
    public string WhisperServerPath { get; set; } = @"C:\Program Files\whisper\whisper-server.exe";
    public string ModelsDirectory { get; set; } = @"C:\Program Files\whisper\models";
    public string SelectedModelPath { get; set; } = @"C:\Program Files\whisper\models\ggml-large-v3-turbo-q5_0.bin";
    public bool UseWarmServer { get; set; } = false;
    public int ServerIdleUnloadMinutes { get; set; } = 5;
    public int ServerPort { get; set; } = 8178;

    // Transcription options
    public string Language { get; set; } = "en";
    public bool IncludeTimestampsInTxt { get; set; } = false;
    public bool IncludeSpeakersInTxt { get; set; } = true;
    public string InitialPrompt { get; set; } = string.Empty;
    public bool EnableHallucinationGuard { get; set; } = true;
    public double NoSpeechThreshold { get; set; } = 0.6;
    public bool EnableVad { get; set; } = false;
    public string VadModelPath { get; set; } = string.Empty;
    public string ExtraCliArgs { get; set; } = string.Empty;

    // Save options (two mutually exclusive toggles; both false => PromptSaveAs)
    public bool AutoSaveSameFolder { get; set; } = true;
    public bool AutoSaveDefaultFolder { get; set; } = false;
    public string DefaultOutputFolder { get; set; } = DefaultTranscriptsDirectory();
    public ConflictResolution ConflictResolution { get; set; } = ConflictResolution.AutoNewTimestamp;
    public OutputFormatFlags OutputFormats { get; set; } = OutputFormatFlags.Txt;
    public bool SkipAlreadyTranscribed { get; set; } = false;
    public bool CopyToClipboardOnComplete { get; set; } = false;

    // Diarization & Voice Profiles (sherpa-onnx)
    public bool EnableDiarization { get; set; } = true;
    public string SegmentationModelPath { get; set; } = DefaultSegmentationModelPath();
    public string EmbeddingModelPath { get; set; } = DefaultEmbeddingModelPath();
    public float DiarizationClusterThreshold { get; set; } = 0.50f;
    public float VoiceMatchThreshold { get; set; } = 0.58f;
    public int ExpectedSpeakerCount { get; set; } = -1;
    public string OnnxProvider { get; set; } = "cpu";
    public int OnnxThreads { get; set; } = 4;

    // Watched folders
    public List<WatchedFolderConfig> WatchedFolders { get; set; } = [];

    // UI & Directory Opus integration
    public bool RestorePreviousPaneOnClose { get; set; } = true;
    public double DockedWidth { get; set; } = 440;
    public double UiScale { get; set; } = 1.0;
    public double ResultFontSize { get; set; } = 12.0;
    public bool ShowToolTips { get; set; } = true;
    public static bool GlobalShowToolTips { get; set; } = true;
    public bool DockInsideWhenRoom { get; set; } = false;
    public double PopoutWidth { get; set; } = 1060;
    public double PopoutHeight { get; set; } = 720;
    public double? PopoutLeft { get; set; }
    public double? PopoutTop { get; set; }
    public bool StartPoppedOut { get; set; } = false;
    public bool ApplyDOpusLabelOnComplete { get; set; } = false;
    public string DOpusLabelName { get; set; } = "Transcribed";
    public string DOpusRtPath { get; set; } = @"C:\Program Files\GPSoftware\Directory Opus\dopusrt.exe";
    public string PostTranscribeHookCommand { get; set; } = string.Empty;
    public string FfmpegPath { get; set; } = string.Empty;

    [JsonIgnore]
    public SaveDestinationMode EffectiveSaveMode
    {
        get
        {
            if (AutoSaveSameFolder) return SaveDestinationMode.SameFolder;
            if (AutoSaveDefaultFolder) return SaveDestinationMode.DefaultFolder;
            return SaveDestinationMode.PromptSaveAs;
        }
    }

    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DOpusWhisper");

    public static string SherpaModelsDirectory =>
        Path.Combine(AppDataDirectory, "models");

    public static string TempRootDirectory =>
        Path.Combine(Path.GetTempPath(), "DOpusWhisper");

    public static string DefaultSegmentationModelPath() =>
        Path.Combine(SherpaModelsDirectory, "pyannote-segmentation-3-0", "model.onnx");

    public static string DefaultEmbeddingModelPath() =>
        Path.Combine(SherpaModelsDirectory, "wespeaker_en_voxceleb_resnet34_LM.onnx");

    public static string DefaultTranscriptsDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Transcripts");

    public void NormalizeSaveToggles()
    {
        // Keep AutoSaveSameFolder and AutoSaveDefaultFolder mutually exclusive
        if (AutoSaveSameFolder && AutoSaveDefaultFolder)
        {
            AutoSaveDefaultFolder = false;
        }
    }

    public AppSettings Clone()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(this);
        return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
    }
}
