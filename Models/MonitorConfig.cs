using System.Text.Json.Serialization;

namespace DisplayFlow.Models;

public class TargetSignalSnapshot
{
    public ulong PixelRate { get; set; }
    public uint HSyncNum { get; set; }
    public uint HSyncDen { get; set; }
    public uint VSyncNum { get; set; }
    public uint VSyncDen { get; set; }
    public uint ActiveWidth { get; set; }
    public uint ActiveHeight { get; set; }
    public uint TotalWidth { get; set; }
    public uint TotalHeight { get; set; }
    public uint VideoStandard { get; set; }
    public uint ScanLineOrdering { get; set; }

    public TargetSignalSnapshot Clone() => new()
    {
        PixelRate = PixelRate,
        HSyncNum = HSyncNum,
        HSyncDen = HSyncDen,
        VSyncNum = VSyncNum,
        VSyncDen = VSyncDen,
        ActiveWidth = ActiveWidth,
        ActiveHeight = ActiveHeight,
        TotalWidth = TotalWidth,
        TotalHeight = TotalHeight,
        VideoStandard = VideoStandard,
        ScanLineOrdering = ScanLineOrdering
    };
}

public class MonitorConfig
{
    public string MonitorDevicePath { get; set; } = string.Empty;
    public string HardwareId { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsPrimary { get; set; }
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint RefreshRateNumerator { get; set; }
    public uint RefreshRateDenominator { get; set; } = 1;
    public int PositionX { get; set; }
    public int PositionY { get; set; }
    public uint Rotation { get; set; } = 1; // DISPLAYCONFIG_ROTATION_IDENTITY
    public uint Scaling { get; set; } = 128; // DISPLAYCONFIG_SCALING_PREFERRED
    public int DpiPercent { get; set; } = 100; // 0 = do not change
    public int MaxRefreshRateHz { get; set; }
    public List<int> SupportedRefreshRates { get; set; } = [];
    public uint MaxWidth { get; set; }
    public uint MaxHeight { get; set; }
    public List<string> SupportedResolutions { get; set; } = [];
    public bool SupportsHdr { get; set; }
    public bool SupportsWcg { get; set; }
    public bool HdrEnabled { get; set; }
    public bool WcgEnabled { get; set; }
    public string? WallpaperPath { get; set; }
    public TargetSignalSnapshot? CapturedTargetSignal { get; set; }

    [JsonIgnore]
    public double RefreshRateHz =>
        RefreshRateDenominator == 0 ? 0 : (double)RefreshRateNumerator / RefreshRateDenominator;

    [JsonIgnore]
    public int RefreshRateRounded => (int)Math.Round(RefreshRateHz);

    public MonitorConfig Clone() => new()
    {
        MonitorDevicePath = MonitorDevicePath,
        HardwareId = HardwareId,
        FriendlyName = FriendlyName,
        IsActive = IsActive,
        IsPrimary = IsPrimary,
        Width = Width,
        Height = Height,
        RefreshRateNumerator = RefreshRateNumerator,
        RefreshRateDenominator = RefreshRateDenominator,
        PositionX = PositionX,
        PositionY = PositionY,
        Rotation = Rotation,
        Scaling = Scaling,
        DpiPercent = DpiPercent,
        MaxRefreshRateHz = MaxRefreshRateHz,
        SupportedRefreshRates = [.. SupportedRefreshRates],
        MaxWidth = MaxWidth,
        MaxHeight = MaxHeight,
        SupportedResolutions = [.. SupportedResolutions],
        SupportsHdr = SupportsHdr,
        SupportsWcg = SupportsWcg,
        HdrEnabled = HdrEnabled,
        WcgEnabled = WcgEnabled,
        WallpaperPath = WallpaperPath,
        CapturedTargetSignal = CapturedTargetSignal?.Clone()
    };

    public static string ExtractHardwareId(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
            return string.Empty;

        // Format: \\?\DISPLAY#VEND1234#7&553f4d2&6&UID776#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
        var parts = devicePath.Split('#', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
            return parts[1].Trim().ToUpperInvariant();

        return string.Empty;
    }
}
