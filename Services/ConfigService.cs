using System.IO;
using System.Text.Json;
using DisplayFlow.Models;

namespace DisplayFlow.Services;

public class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string ConfigDirectory { get; }
    public string ConfigFilePath { get; }

    public ConfigService(string? customDirectory = null)
    {
        ConfigDirectory = customDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DisplayFlow");
        ConfigFilePath = Path.Combine(ConfigDirectory, "config.json");
    }

    public AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var json = File.ReadAllText(ConfigFilePath);
                var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (config != null && config.Profiles.Count > 0)
                    return config;
            }
        }
        catch
        {
            // Fall through to creating default config
        }

        var defaultConfig = CreateDefaultConfig();
        Save(defaultConfig);
        return defaultConfig;
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(ConfigDirectory);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tempPath = ConfigFilePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigFilePath, overwrite: true);
    }

    public static string SerializeToJson(AppConfig config) =>
        JsonSerializer.Serialize(config, JsonOptions);

    public static AppConfig? DeserializeFromJson(string json) =>
        JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);

    public static AppConfig CreateDefaultConfig()
    {
        List<MonitorConfig> detected = [];
        try
        {
            detected = new DisplayService().GetConnectedMonitors().Select(m => m.ToMonitorConfig()).ToList();
        }
        catch
        {
            // Headless or restricted environments fall back to an empty starter profile.
        }

        var defaultProfile = new DisplayProfile
        {
            Name = "Desktop",
            Description = detected.Count > 0
                ? $"Auto-detected setup ({detected.Count} monitor{(detected.Count == 1 ? "" : "s")})"
                : "Default display profile",
            IsDefault = true,
            Monitors = detected
        };

        return new AppConfig
        {
            Profiles = [defaultProfile],
            LastActiveProfileId = defaultProfile.Id,
            ApplyLastProfileOnStartup = true,
            MinimizeToTrayOnClose = true,
            StartMinimized = true,
            WallpaperPosition = 4
        };
    }
}
