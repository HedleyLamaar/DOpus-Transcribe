namespace DOpusWhisper.Core.Models;

public sealed class QueueItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public DateTime FileCreatedAt { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public long FileSizeBytes { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.Zero;
    public QueueItemStatus Status { get; set; } = QueueItemStatus.Pending;
    public QueueItemSource Source { get; set; } = QueueItemSource.Manual;
    public string? WatchedFolderId { get; set; }
    public double ProgressPercent { get; set; }
    public string? StatusDetail { get; set; }
    public bool HasExistingTranscript { get; set; }
    public List<string> ExistingTranscriptPaths { get; set; } = [];
    public List<string> OutputPaths { get; set; } = [];
    public string? ErrorMessage { get; set; }
    public double? RealTimeFactor { get; set; }
    public TimeSpan? ElapsedProcessingTime { get; set; }
    public string? LastTranscriptJsonPath { get; set; }

    public string DurationFormatted =>
        Duration.TotalHours >= 1
            ? Duration.ToString(@"h\:mm\:ss")
            : Duration.ToString(@"mm\:ss");

    public string CreatedFormatted =>
        FileCreatedAt == default ? "—" : FileCreatedAt.ToString("yyyy-MM-dd HH:mm");

    public string StatusDisplay => Status switch
    {
        QueueItemStatus.Pending => "Queued",
        QueueItemStatus.Inbox => "Inbox",
        QueueItemStatus.Running => $"Running {ProgressPercent:0}%",
        QueueItemStatus.Diarizing => $"Diarizing {ProgressPercent:0}%",
        QueueItemStatus.Completed => "Done",
        QueueItemStatus.Failed => "Failed",
        QueueItemStatus.Canceled => "Canceled",
        QueueItemStatus.Skipped => "Skipped",
        _ => Status.ToString()
    };
}
