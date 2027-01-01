using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed class QueueStore
{
    private readonly object _lock = new();
    public string QueuePath { get; }

    public QueueStore(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppSettings.AppDataDirectory;
        QueuePath = Path.Combine(dir, "queue.json");
    }

    public List<QueueItem> Load()
    {
        lock (_lock)
        {
            var items = AtomicFileHelper.ReadJsonOrDefault<List<QueueItem>>(QueuePath) ?? [];
            // Recover any jobs that were mid-flight when the app closed
            foreach (var item in items)
            {
                if (item.Status is QueueItemStatus.Running or QueueItemStatus.Diarizing)
                {
                    item.Status = QueueItemStatus.Pending;
                    item.ProgressPercent = 0;
                    item.StatusDetail = "Recovered after restart";
                }
            }
            return items;
        }
    }

    public void Save(IEnumerable<QueueItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        lock (_lock)
        {
            AtomicFileHelper.WriteJsonAtomic(QueuePath, items.ToList());
        }
    }
}
