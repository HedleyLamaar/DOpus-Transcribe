using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed class SettingsStore
{
    private readonly object _lock = new();
    public string SettingsPath { get; }

    public SettingsStore(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppSettings.AppDataDirectory;
        SettingsPath = Path.Combine(dir, "settings.json");
    }

    public AppSettings Load()
    {
        lock (_lock)
        {
            var settings = AtomicFileHelper.ReadJsonOrDefault<AppSettings>(SettingsPath) ?? new AppSettings();
            settings.NormalizeSaveToggles();
            return settings;
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_lock)
        {
            settings.NormalizeSaveToggles();
            AtomicFileHelper.WriteJsonAtomic(SettingsPath, settings);
        }
    }
}
