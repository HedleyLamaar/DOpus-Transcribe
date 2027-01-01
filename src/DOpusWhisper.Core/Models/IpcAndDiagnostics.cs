namespace DOpusWhisper.Core.Models;

public sealed class ListerBounds
{
    public long Hwnd { get; set; }
    public string Title { get; set; } = string.Empty;
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }
    public int PreviousViewPane { get; set; }
    public int PreviousMetaPane { get; set; }
}

public sealed class IpcMessage
{
    public IpcCommandType Command { get; set; } = IpcCommandType.ShowPanel;
    public List<string> Files { get; set; } = [];
    public bool StartImmediately { get; set; } = true;
    public bool PopOut { get; set; }
    public ListerBounds? Lister { get; set; }
}

public sealed class DiagnosticCheckItem
{
    public string Name { get; set; } = string.Empty;
    public bool IsOk { get; set; }
    public bool IsOptional { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}

public sealed class EnvironmentReport
{
    public bool WhisperCliFound { get; set; }
    public bool WhisperServerFound { get; set; }
    public bool SelectedModelFound { get; set; }
    public List<string> DiscoveredModels { get; set; } = [];
    public bool FfmpegFound { get; set; }
    public string? FfmpegPath { get; set; }
    public bool SherpaSegmentationModelFound { get; set; }
    public bool SherpaEmbeddingModelFound { get; set; }
    public bool VadModelFound { get; set; }
    public bool DOpusRtFound { get; set; }
    public bool DOpusScriptAddInsFound { get; set; }
    public string DOpusScriptAddInsPath { get; set; } = string.Empty;
    public string AppDataPath { get; set; } = string.Empty;
    public List<DiagnosticCheckItem> Checks { get; set; } = [];
}

public sealed class TranscriptionProgressInfo
{
    public string JobId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Stage { get; set; } = string.Empty;
    public double Percent { get; set; }
    public string? ComputeDevice { get; set; }
    public TimeSpan Elapsed { get; set; }
    public double? RealTimeFactor { get; set; }
}
