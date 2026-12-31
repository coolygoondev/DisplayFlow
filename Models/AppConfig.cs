namespace DisplayFlow.Models;

public class AppConfig
{
    public List<DisplayProfile> Profiles { get; set; } = new();
    public string? LastActiveProfileId { get; set; }
    public string? DefaultDesktopFolderPath { get; set; }
    public bool ApplyLastProfileOnStartup { get; set; } = true;
    public string? StartupProfileId { get; set; } // null = last active profile
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartMinimized { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool RollbackOnFailure { get; set; } = true;
    public int WallpaperPosition { get; set; } = 4; // DWPOS_FILL
}
