using System.Text.Json;

namespace Stitcher;

/// <summary>
/// Stores and persists user configuration in appsettings.json next to the executable.
/// </summary>
public sealed class AppSettings
{
    private static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // UI & Explorer integration preferences
    public bool ShowNotifications { get; set; } = true;
    public bool MinimalNotification { get; set; } = true;
    public bool ShowContextMenuIcon { get; set; } = true;
    public string ContextMenuPosition { get; set; } = "Default"; // Valid values: "Default", "Top", or "Bottom"
    public bool RemoveMenuOnExit { get; set; } = false;

    // Output file naming preferences
    public string DefaultSaveFileName { get; set; } = "project_context";
    public bool AppendTimestampSuffix { get; set; } = true;
    public string DefaultSaveDirectory { get; set; } = string.Empty;

    // Directory names excluded during recursive traversal
    public List<string> IgnoredDirectories { get; set; } = new()
    {
        "node_modules", ".git", "bin", "obj", ".vs", ".idea", "dist", "build", "__pycache__"
    };

    // Whitelisted file extensions eligible for context packing
    public List<string> AllowedExtensions { get; set; } = new()
    {
        ".cs", ".html", ".css", ".js", ".ts", ".jsx", ".tsx",
        ".json", ".py", ".glsl", ".shader", ".xml", ".md", ".txt", ".yaml", ".yml"
    };

    /// <summary>
    /// Loads settings from disk, creating a default configuration file if none exists.
    /// </summary>
    public static AppSettings Load()
    {
        if (!File.Exists(ConfigPath))
        {
            var defaultSettings = new AppSettings();
            defaultSettings.Save();
            return defaultSettings;
        }

        try
        {
            var json = File.ReadAllText(ConfigPath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// Serializes current settings to appsettings.json.
    /// </summary>
    public void Save()
    {
        var json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(ConfigPath, json);
    }

    /// <summary>
    /// Builds the default output filename with an optional timestamp suffix.
    /// </summary>
    public string BuildDefaultFileName()
    {
        string baseName = string.IsNullOrWhiteSpace(DefaultSaveFileName)
            ? "project_context"
            : Path.GetFileNameWithoutExtension(DefaultSaveFileName.Trim());

        string suffix = AppendTimestampSuffix
            ? $"_{DateTime.Now:yyyyMMdd_HHmmss}"
            : string.Empty;

        return $"{baseName}{suffix}.txt";
    }

    public static string GetConfigFilePath() => ConfigPath;
}
