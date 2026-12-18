using System.Text.Json;
using TaskbarMonitor.Core.Models;

namespace TaskbarMonitor.Core.Storage;

/// <summary>
/// Persists user settings atomically under %AppData%\TaskbarMonitor\settings.json.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string SettingsFilePath { get; }

    public SettingsStore(string? customFilePath = null)
    {
        SettingsFilePath = string.IsNullOrWhiteSpace(customFilePath)
            ? GetDefaultSettingsPath()
            : customFilePath;
    }

    public static string GetDefaultSettingsPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "TaskbarMonitor", "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                var defaults = new AppSettings();
                defaults.EnsureAtLeastOneMetricVisible();
                return defaults;
            }

            string json = File.ReadAllText(SettingsFilePath);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            AppSettings result = loaded ?? new AppSettings();
            result.EnsureAtLeastOneMetricVisible();
            return result;
        }
        catch
        {
            var fallback = new AppSettings();
            fallback.EnsureAtLeastOneMetricVisible();
            return fallback;
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.EnsureAtLeastOneMetricVisible();

        string? directory = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = SettingsFilePath + ".tmp";
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, SettingsFilePath, overwrite: true);
    }
}
