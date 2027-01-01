namespace DOpusWhisper.Core.Models;

public enum SaveDestinationMode
{
    SameFolder = 0,
    DefaultFolder = 1,
    PromptSaveAs = 2
}

public enum ConflictResolution
{
    AutoNewTimestamp = 0,
    Overwrite = 1
}

public enum QueueItemStatus
{
    Pending = 0,
    Inbox = 1,
    Running = 2,
    Diarizing = 3,
    Completed = 4,
    Failed = 5,
    Canceled = 6,
    Skipped = 7
}

public enum QueueItemSource
{
    Manual = 0,
    WatchedFolder = 1,
    DragAndDrop = 2,
    DOpusSelection = 3
}

public enum WatchedArrivalMode
{
    ManualTriage = 0,
    AutoTranscribe = 1
}

public enum PostProcessAction
{
    Keep = 0,
    MoveToProcessed = 1,
    Recycle = 2
}

[Flags]
public enum OutputFormatFlags
{
    None = 0,
    Txt = 1 << 0,
    Srt = 1 << 1,
    Vtt = 1 << 2,
    Md = 1 << 3,
    All = Txt | Srt | Vtt | Md
}

public enum IpcCommandType
{
    AddFiles = 0,
    ShowPanel = 1,
    TogglePanel = 2,
    PopOut = 3,
    Dock = 4,
    UpdateListerBounds = 5,
    ClosePanel = 6,
    OpenSettings = 7,
    Ping = 8
}
