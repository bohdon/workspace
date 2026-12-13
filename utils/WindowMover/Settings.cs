using System;
using System.IO;
using System.Text.Json;

namespace WindowMover;

sealed class WindowMoverSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WindowMover",
        "settings.json");

    /// <summary>
    /// When false (default): RMB resizes, MMB maximizes/restores.
    /// When true: MMB resizes, RMB maximizes/restores.
    /// (Win+Alt+RMB Minimize and Win+Ctrl+RMB Close always stay on RMB.)
    /// </summary>
    public bool SwapResizeAndMaximize { get; set; }

    public static WindowMoverSettings Load()
    {
        string path = FilePath;
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<WindowMoverSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    DebugLogger.Info(
                        $"Loaded settings from {path} (SwapResizeAndMaximize={loaded.SwapResizeAndMaximize})");
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Warn($"Failed to load settings from {path}: {ex.Message}");
        }

        return new WindowMoverSettings();
    }

    public void Save()
    {
        string path = FilePath;
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(path, json);
            DebugLogger.Info($"Saved settings to {path} (SwapResizeAndMaximize={SwapResizeAndMaximize})");
        }
        catch (Exception ex)
        {
            DebugLogger.Warn($"Failed to save settings to {path}: {ex.Message}");
        }
    }
}
