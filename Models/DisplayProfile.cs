namespace DisplayFlow.Models;

public class DisplayProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("D");
    public string Name { get; set; } = "Neues Profil";
    public string Description { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public string? DesktopFolderPath { get; set; }
    public HotkeyConfig Hotkey { get; set; } = new();
    public List<MonitorConfig> Monitors { get; set; } = new();
    public AudioProfileConfig Audio { get; set; } = new();

    public DisplayProfile Clone(string? newName = null) => new()
    {
        Id = Guid.NewGuid().ToString("D"),
        Name = newName ?? $"{Name} (Kopie)",
        Description = Description,
        IsDefault = false,
        DesktopFolderPath = DesktopFolderPath,
        Hotkey = new HotkeyConfig(), // avoid duplicate hotkey on clone
        Monitors = Monitors.Select(m => m.Clone()).ToList(),
        Audio = Audio.Clone()
    };
}
