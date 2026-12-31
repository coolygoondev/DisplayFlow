using System.Runtime.InteropServices;
using DisplayFlow.Models;
using static DisplayFlow.Native.DisplayConfigInterop;

namespace DisplayFlow.Services;

public class ConnectedMonitorInfo
{
    public LUID AdapterId { get; init; }
    public uint TargetId { get; init; }
    public uint SourceId { get; init; }
    public uint OutputTechnology { get; init; }
    public string MonitorDevicePath { get; init; } = string.Empty;
    public string HardwareId { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public string GdiDeviceName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public bool IsPrimary { get; init; }
    public uint Width { get; init; }
    public uint Height { get; init; }
    public uint RefreshRateNumerator { get; init; }
    public uint RefreshRateDenominator { get; init; } = 1;
    public int PositionX { get; init; }
    public int PositionY { get; init; }
    public uint Rotation { get; init; } = DISPLAYCONFIG_ROTATION_IDENTITY;
    public uint Scaling { get; init; } = DISPLAYCONFIG_SCALING_PREFERRED;
    public uint ScanLineOrdering { get; init; } = DISPLAYCONFIG_SCANLINE_ORDERING_PROGRESSIVE;
    public int DpiPercent { get; init; } = 100;
    public int MaxRefreshRateHz { get; init; }
    public List<int> SupportedRefreshRates { get; init; } = [];
    public uint MaxWidth { get; init; }
    public uint MaxHeight { get; init; }
    public List<string> SupportedResolutions { get; init; } = [];
    public bool SupportsHdr { get; init; }
    public bool SupportsWcg { get; init; }
    public bool HdrEnabled { get; init; }
    public bool WcgEnabled { get; init; }
    public TargetSignalSnapshot? CapturedTargetSignal { get; init; }

    public MonitorConfig ToMonitorConfig() => new()
    {
        MonitorDevicePath = MonitorDevicePath,
        HardwareId = HardwareId,
        FriendlyName = FriendlyName,
        IsActive = IsActive,
        IsPrimary = IsPrimary,
        Width = Width,
        Height = Height,
        RefreshRateNumerator = RefreshRateNumerator,
        RefreshRateDenominator = RefreshRateDenominator == 0 ? 1 : RefreshRateDenominator,
        PositionX = PositionX,
        PositionY = PositionY,
        Rotation = Rotation == 0 ? DISPLAYCONFIG_ROTATION_IDENTITY : Rotation,
        Scaling = Scaling == 0 ? DISPLAYCONFIG_SCALING_PREFERRED : Scaling,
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
        CapturedTargetSignal = CapturedTargetSignal?.Clone()
    };
}

public class DisplayService
{
    private readonly record struct TargetKey(ulong AdapterKey, uint TargetId);

    public List<ConnectedMonitorInfo> GetConnectedMonitors()
    {
        QueryPaths(QDC_ALL_PATHS, out var paths, out var modes);

        var monitors = new Dictionary<TargetKey, ConnectedMonitorInfo>();
        var activeKeys = new HashSet<TargetKey>();

        // First process active paths so active metadata wins during deduplication
        foreach (var path in paths.OrderByDescending(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0))
        {
            if (!path.targetInfo.targetAvailable)
                continue;

            var key = new TargetKey(path.targetInfo.adapterId.ToUInt64(), path.targetInfo.id);
            bool isActive = (path.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;

            if (monitors.ContainsKey(key) && (!isActive || activeKeys.Contains(key)))
                continue;

            var targetName = GetTargetDeviceName(path.targetInfo.adapterId, path.targetInfo.id);
            var friendlyName = !string.IsNullOrWhiteSpace(targetName.monitorFriendlyDeviceName)
                ? targetName.monitorFriendlyDeviceName.Trim()
                : string.Empty;
            var devicePath = targetName.monitorDevicePath ?? string.Empty;
            var hardwareId = MonitorConfig.ExtractHardwareId(devicePath);

            if (string.IsNullOrWhiteSpace(friendlyName))
                friendlyName = string.IsNullOrWhiteSpace(hardwareId) ? $"Monitor {path.targetInfo.id}" : hardwareId;

            uint width = 0, height = 0;
            int posX = 0, posY = 0;
            bool isPrimary = false;
            uint refreshNum = path.targetInfo.refreshRate.Numerator;
            uint refreshDen = path.targetInfo.refreshRate.Denominator == 0 ? 1 : path.targetInfo.refreshRate.Denominator;
            string gdiName = string.Empty;
            int dpiPercent = 0;
            TargetSignalSnapshot? signal = null;

            if (isActive)
            {
                activeKeys.Add(key);
                gdiName = GetSourceDeviceName(path.sourceInfo.adapterId, path.sourceInfo.id);
                dpiPercent = GetSourceDpiPercent(path.sourceInfo.adapterId, path.sourceInfo.id);

                if (path.sourceInfo.modeInfoIdx < modes.Length &&
                    modes[path.sourceInfo.modeInfoIdx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                {
                    var sm = modes[path.sourceInfo.modeInfoIdx].sourceMode;
                    width = sm.width;
                    height = sm.height;
                    posX = sm.position.x;
                    posY = sm.position.y;
                    isPrimary = posX == 0 && posY == 0;
                }

                if (path.targetInfo.modeInfoIdx < modes.Length &&
                    modes[path.targetInfo.modeInfoIdx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
                {
                    var sig = modes[path.targetInfo.modeInfoIdx].targetMode.targetVideoSignalInfo;
                    signal = new TargetSignalSnapshot
                    {
                        PixelRate = sig.pixelRate,
                        HSyncNum = sig.hSyncFreq.Numerator,
                        HSyncDen = sig.hSyncFreq.Denominator,
                        VSyncNum = sig.vSyncFreq.Numerator,
                        VSyncDen = sig.vSyncFreq.Denominator,
                        ActiveWidth = sig.activeSize.cx,
                        ActiveHeight = sig.activeSize.cy,
                        TotalWidth = sig.totalSize.cx,
                        TotalHeight = sig.totalSize.cy,
                        VideoStandard = sig.videoStandard,
                        ScanLineOrdering = sig.scanLineOrdering
                    };

                    if (sig.vSyncFreq.Denominator > 0 && sig.vSyncFreq.Numerator > 0)
                    {
                        refreshNum = sig.vSyncFreq.Numerator;
                        refreshDen = sig.vSyncFreq.Denominator;
                    }
                }
            }

            bool supportsHdr = false;
            bool supportsWcg = false;
            bool hdrEnabled = false;
            bool wcgEnabled = false;

            if (isActive)
            {
                var (sHdr, sWcg, eHdr, eWcg) = QueryRealColorCapabilities(path.targetInfo.adapterId, path.targetInfo.id);
                supportsHdr = sHdr;
                supportsWcg = sWcg;
                hdrEnabled = eHdr;
                wcgEnabled = eWcg;
            }

            List<int> supportedRates = [];
            int maxHz = 0;
            List<string> supportedResolutions = [];
            uint maxWidth = 0, maxHeight = 0;
            if (isActive && !string.IsNullOrWhiteSpace(gdiName) && width > 0 && height > 0)
            {
                supportedRates = GetSupportedRefreshRates(gdiName, width, height);
                if (supportedRates.Count > 0)
                    maxHz = supportedRates[0];

                var resList = GetSupportedResolutions(gdiName);
                if (resList.Count > 0)
                {
                    maxWidth = resList[0].Width;
                    maxHeight = resList[0].Height;
                    supportedResolutions = resList.Select(r => $"{r.Width}×{r.Height}").ToList();
                }
            }

            if (maxWidth == 0 && width > 0 && height > 0)
            {
                maxWidth = width;
                maxHeight = height;
                supportedResolutions = [$"{width}×{height}"];
            }

            if (maxHz == 0 && refreshDen > 0 && refreshNum > 0)
            {
                maxHz = (int)Math.Round((double)refreshNum / refreshDen);
                supportedRates = [maxHz];
            }

            monitors[key] = new ConnectedMonitorInfo
            {
                AdapterId = path.targetInfo.adapterId,
                TargetId = path.targetInfo.id,
                SourceId = path.sourceInfo.id,
                OutputTechnology = path.targetInfo.outputTechnology,
                MonitorDevicePath = devicePath,
                HardwareId = hardwareId,
                FriendlyName = friendlyName,
                GdiDeviceName = gdiName,
                IsActive = isActive,
                IsPrimary = isPrimary,
                Width = width,
                Height = height,
                RefreshRateNumerator = refreshNum,
                RefreshRateDenominator = refreshDen,
                PositionX = posX,
                PositionY = posY,
                Rotation = path.targetInfo.rotation == 0 ? DISPLAYCONFIG_ROTATION_IDENTITY : path.targetInfo.rotation,
                Scaling = path.targetInfo.scaling == 0 ? DISPLAYCONFIG_SCALING_PREFERRED : path.targetInfo.scaling,
                ScanLineOrdering = path.targetInfo.scanLineOrdering,
                DpiPercent = dpiPercent,
                MaxRefreshRateHz = maxHz,
                SupportedRefreshRates = supportedRates,
                MaxWidth = maxWidth,
                MaxHeight = maxHeight,
                SupportedResolutions = supportedResolutions,
                SupportsHdr = supportsHdr,
                SupportsWcg = supportsWcg,
                HdrEnabled = hdrEnabled,
                WcgEnabled = wcgEnabled,
                CapturedTargetSignal = signal
            };
        }

        return monitors.Values
            .OrderByDescending(m => m.IsPrimary)
            .ThenByDescending(m => m.IsActive)
            .ThenBy(m => m.PositionX)
            .ThenBy(m => m.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public List<MonitorConfig> CaptureCurrentConfiguration(DisplayProfile existingProfile)
    {
        var connected = GetConnectedMonitors();
        var result = new List<MonitorConfig>();

        foreach (var info in connected)
        {
            var cfg = info.ToMonitorConfig();

            // Preserve existing wallpaper and fallback dimensions for currently disabled monitors
            var prev = FindMatchingConfig(existingProfile.Monitors, info);
            if (prev != null)
            {
                cfg.WallpaperPath = prev.WallpaperPath;
                if (!cfg.IsActive)
                {
                    if (cfg.Width == 0) cfg.Width = prev.Width;
                    if (cfg.Height == 0) cfg.Height = prev.Height;
                    if (cfg.RefreshRateNumerator == 0)
                    {
                        cfg.RefreshRateNumerator = prev.RefreshRateNumerator;
                        cfg.RefreshRateDenominator = prev.RefreshRateDenominator == 0 ? 1 : prev.RefreshRateDenominator;
                    }
                    if (cfg.DpiPercent == 0) cfg.DpiPercent = prev.DpiPercent;
                    if (cfg.MaxRefreshRateHz == 0) cfg.MaxRefreshRateHz = prev.MaxRefreshRateHz;
                    if (cfg.SupportedRefreshRates.Count == 0 && prev.SupportedRefreshRates.Count > 0)
                        cfg.SupportedRefreshRates = [.. prev.SupportedRefreshRates];
                    if (cfg.MaxWidth == 0) cfg.MaxWidth = prev.MaxWidth;
                    if (cfg.MaxHeight == 0) cfg.MaxHeight = prev.MaxHeight;
                    if (cfg.SupportedResolutions.Count == 0 && prev.SupportedResolutions.Count > 0)
                        cfg.SupportedResolutions = [.. prev.SupportedResolutions];
                    cfg.PositionX = prev.PositionX;
                    cfg.PositionY = prev.PositionY;
                }
            }

            result.Add(cfg);
        }

        return result;
    }

    public (bool Success, string Message) ApplyProfile(DisplayProfile profile)
    {
        var activeDesired = profile.Monitors.Where(m => m.IsActive).ToList();
        if (activeDesired.Count == 0)
            return (false, "Mindestens ein Monitor muss im Profil aktiv sein.");

        QueryPaths(QDC_ALL_PATHS, out var allPaths, out _);
        var connected = GetConnectedMonitors();

        // Match desired active monitors to currently connected physical targets
        var matchedPairs = new List<(MonitorConfig Config, ConnectedMonitorInfo Physical)>();
        var usedTargets = new HashSet<TargetKey>();

        foreach (var desired in activeDesired)
        {
            var phys = FindMatchingConnected(connected, desired, usedTargets);
            if (phys == null)
                return (false, $"Monitor '{desired.FriendlyName}' wurde nicht gefunden (evtl. ausgeschaltet oder getrennt).");

            usedTargets.Add(new TargetKey(phys.AdapterId.ToUInt64(), phys.TargetId));
            matchedPairs.Add((desired, phys));
        }

        // Normalize coordinates so the Primary monitor is strictly at (0, 0)
        var primaryPair = matchedPairs.FirstOrDefault(p => p.Config.IsPrimary);
        if (primaryPair.Config == null)
            primaryPair = matchedPairs[0];

        int offsetX = primaryPair.Config.PositionX;
        int offsetY = primaryPair.Config.PositionY;

        // Gather available source IDs per adapter from QDC_ALL_PATHS
        var adapterSources = new Dictionary<ulong, List<uint>>();
        foreach (var p in allPaths)
        {
            var key = p.sourceInfo.adapterId.ToUInt64();
            if (!adapterSources.TryGetValue(key, out var list))
            {
                list = [];
                adapterSources[key] = list;
            }
            if (!list.Contains(p.sourceInfo.id))
                list.Add(p.sourceInfo.id);
        }
        foreach (var list in adapterSources.Values)
            list.Sort();

        // Assign unique sourceId per adapter for each active monitor
        var usedSources = new Dictionary<ulong, HashSet<uint>>();
        var assignments = new List<(MonitorConfig Config, ConnectedMonitorInfo Physical, uint SourceId)>();

        foreach (var (cfg, phys) in matchedPairs)
        {
            var aKey = phys.AdapterId.ToUInt64();
            if (!usedSources.TryGetValue(aKey, out var usedSet))
            {
                usedSet = [];
                usedSources[aKey] = usedSet;
            }

            // Prefer existing sourceId if still unused on this adapter
            uint chosenSource;
            if (!usedSet.Contains(phys.SourceId) &&
                allPaths.Any(p => p.targetInfo.adapterId.EqualsLuid(phys.AdapterId) &&
                                  p.targetInfo.id == phys.TargetId &&
                                  p.sourceInfo.id == phys.SourceId))
            {
                chosenSource = phys.SourceId;
            }
            else
            {
                var candidate = allPaths.FirstOrDefault(p =>
                    p.targetInfo.adapterId.EqualsLuid(phys.AdapterId) &&
                    p.targetInfo.id == phys.TargetId &&
                    !usedSet.Contains(p.sourceInfo.id));

                if (!candidate.targetInfo.targetAvailable)
                    return (false, $"Keine freie Videoquelle für '{cfg.FriendlyName}' verfügbar.");

                chosenSource = candidate.sourceInfo.id;
            }

            usedSet.Add(chosenSource);
            assignments.Add((cfg, phys, chosenSource));
        }

        // Attempt 1: With exact CapturedTargetSignal (if every active monitor has one)
        int applyResult = -1;
        bool allHaveSignal = assignments.All(a => a.Config.CapturedTargetSignal is { PixelRate: > 0, ActiveWidth: > 0, ActiveHeight: > 0 });
        if (allHaveSignal)
        {
            BuildDisplayConfig(assignments, offsetX, offsetY, includeTargetModes: true, includeRefreshRate: true, out var paths1, out var modes1);
            int val = SetDisplayConfig((uint)paths1.Length, paths1, (uint)modes1.Length, modes1,
                SDC_VALIDATE | SDC_USE_SUPPLIED_DISPLAY_CONFIG);
            if (val == ERROR_SUCCESS)
            {
                applyResult = SetDisplayConfig((uint)paths1.Length, paths1, (uint)modes1.Length, modes1,
                    SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE);
            }
        }

        // Attempt 2: Source modes + requested refresh rate with SDC_ALLOW_CHANGES
        if (applyResult != ERROR_SUCCESS)
        {
            BuildDisplayConfig(assignments, offsetX, offsetY, includeTargetModes: false, includeRefreshRate: true, out var paths2, out var modes2);
            applyResult = SetDisplayConfig((uint)paths2.Length, paths2, (uint)modes2.Length, modes2,
                SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
        }

        // Attempt 3: Source modes with driver-selected refresh rate (refreshRate = 0/0)
        if (applyResult != ERROR_SUCCESS)
        {
            BuildDisplayConfig(assignments, offsetX, offsetY, includeTargetModes: false, includeRefreshRate: false, out var paths3, out var modes3);
            applyResult = SetDisplayConfig((uint)paths3.Length, paths3, (uint)modes3.Length, modes3,
                SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
        }

        if (applyResult != ERROR_SUCCESS)
            return (false, $"SetDisplayConfig fehlgeschlagen (Win32-Fehler {applyResult}).");

        // Post-apply refinement for refresh rates and DPI scaling
        try
        {
            Thread.Sleep(250);
            var afterApply = GetConnectedMonitors();
            foreach (var desired in activeDesired)
            {
                var current = FindMatchingConnected(afterApply, desired, new HashSet<TargetKey>());
                if (current == null || !current.IsActive)
                    continue;

                if (!string.IsNullOrWhiteSpace(current.GdiDeviceName) && desired.Width > 0 && desired.Height > 0 && desired.RefreshRateHz > 0)
                {
                    RefineRefreshRate(current.GdiDeviceName, desired.Width, desired.Height, desired.RefreshRateHz);
                }

                if (desired.DpiPercent >= 100)
                {
                    TrySetSourceDpiPercent(current.AdapterId, current.SourceId, desired.DpiPercent);
                }

                if (current.SupportsHdr || desired.SupportsHdr)
                {
                    bool wantAdvancedColor = desired.HdrEnabled || desired.WcgEnabled;
                    TrySetAdvancedColorState(current.AdapterId, current.TargetId, wantAdvancedColor);
                }
            }
        }
        catch
        {
            // Post-apply refinement is best-effort
        }

        return (true, "Display-Konfiguration erfolgreich angewendet.");
    }

    private static (bool SupportsHdr, bool SupportsWcg, bool HdrEnabled, bool WcgEnabled) QueryRealColorCapabilities(LUID adapterId, uint targetId)
    {
        // Windows 11 24H2+ / AC2 distinguishes real HDR (bit 4) from WCG/ACM (bit 6)
        var req2 = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2>(),
                adapterId = adapterId,
                id = targetId
            }
        };

        if (DisplayConfigGetDeviceInfo(ref req2) == ERROR_SUCCESS)
        {
            return (
                req2.HighDynamicRangeSupported,
                req2.WideColorSupported,
                req2.HighDynamicRangeUserEnabled,
                req2.WideColorUserEnabled);
        }

        // Fallback for older Windows 10/11 builds without AC2
        var req1 = GetAdvancedColorInfo(adapterId, targetId);
        return (false, req1.AdvancedColorSupported, false, req1.WideColorEnforced);
    }

    private static DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO GetAdvancedColorInfo(LUID adapterId, uint targetId)
    {
        var req = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(),
                adapterId = adapterId,
                id = targetId
            }
        };
        DisplayConfigGetDeviceInfo(ref req);
        return req;
    }

    private static void TrySetAdvancedColorState(LUID adapterId, uint targetId, bool enable)
    {
        var setReq = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>(),
                adapterId = adapterId,
                id = targetId
            },
            value = enable ? 1u : 0u
        };
        DisplayConfigSetDeviceInfo(ref setReq);
    }

    private static void BuildDisplayConfig(
        List<(MonitorConfig Config, ConnectedMonitorInfo Physical, uint SourceId)> assignments,
        int offsetX,
        int offsetY,
        bool includeTargetModes,
        bool includeRefreshRate,
        out DISPLAYCONFIG_PATH_INFO[] paths,
        out DISPLAYCONFIG_MODE_INFO[] modes)
    {
        var pathList = new List<DISPLAYCONFIG_PATH_INFO>(assignments.Count);
        var modeList = new List<DISPLAYCONFIG_MODE_INFO>(assignments.Count * (includeTargetModes ? 2 : 1));

        foreach (var (cfg, phys, sourceId) in assignments)
        {
            uint sourceModeIdx = (uint)modeList.Count;
            modeList.Add(new DISPLAYCONFIG_MODE_INFO
            {
                infoType = DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE,
                id = sourceId,
                adapterId = phys.AdapterId,
                sourceMode = new DISPLAYCONFIG_SOURCE_MODE
                {
                    width = cfg.Width > 0 ? cfg.Width : (phys.Width > 0 ? phys.Width : 1920),
                    height = cfg.Height > 0 ? cfg.Height : (phys.Height > 0 ? phys.Height : 1080),
                    pixelFormat = DISPLAYCONFIG_PIXELFORMAT_32BPP,
                    position = new POINTL
                    {
                        x = cfg.PositionX - offsetX,
                        y = cfg.PositionY - offsetY
                    }
                }
            });

            uint targetModeIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            if (includeTargetModes && cfg.CapturedTargetSignal is { } sig)
            {
                targetModeIdx = (uint)modeList.Count;
                modeList.Add(new DISPLAYCONFIG_MODE_INFO
                {
                    infoType = DISPLAYCONFIG_MODE_INFO_TYPE_TARGET,
                    id = phys.TargetId,
                    adapterId = phys.AdapterId,
                    targetMode = new DISPLAYCONFIG_TARGET_MODE
                    {
                        targetVideoSignalInfo = new DISPLAYCONFIG_VIDEO_SIGNAL_INFO
                        {
                            pixelRate = sig.PixelRate,
                            hSyncFreq = new DISPLAYCONFIG_RATIONAL { Numerator = sig.HSyncNum, Denominator = sig.HSyncDen },
                            vSyncFreq = new DISPLAYCONFIG_RATIONAL { Numerator = sig.VSyncNum, Denominator = sig.VSyncDen },
                            activeSize = new DISPLAYCONFIG_2DREGION { cx = sig.ActiveWidth, cy = sig.ActiveHeight },
                            totalSize = new DISPLAYCONFIG_2DREGION { cx = sig.TotalWidth, cy = sig.TotalHeight },
                            videoStandard = sig.VideoStandard,
                            scanLineOrdering = sig.ScanLineOrdering
                        }
                    }
                });
            }

            var refresh = includeRefreshRate && cfg.RefreshRateNumerator > 0
                ? new DISPLAYCONFIG_RATIONAL
                {
                    Numerator = cfg.RefreshRateNumerator,
                    Denominator = cfg.RefreshRateDenominator == 0 ? 1 : cfg.RefreshRateDenominator
                }
                : new DISPLAYCONFIG_RATIONAL { Numerator = 0, Denominator = 0 };

            pathList.Add(new DISPLAYCONFIG_PATH_INFO
            {
                sourceInfo = new DISPLAYCONFIG_PATH_SOURCE_INFO
                {
                    adapterId = phys.AdapterId,
                    id = sourceId,
                    modeInfoIdx = sourceModeIdx,
                    statusFlags = 0
                },
                targetInfo = new DISPLAYCONFIG_PATH_TARGET_INFO
                {
                    adapterId = phys.AdapterId,
                    id = phys.TargetId,
                    modeInfoIdx = targetModeIdx,
                    outputTechnology = phys.OutputTechnology,
                    rotation = cfg.Rotation == 0 ? DISPLAYCONFIG_ROTATION_IDENTITY : cfg.Rotation,
                    scaling = cfg.Scaling == 0 ? DISPLAYCONFIG_SCALING_PREFERRED : cfg.Scaling,
                    refreshRate = refresh,
                    scanLineOrdering = includeTargetModes && cfg.CapturedTargetSignal != null
                        ? cfg.CapturedTargetSignal.ScanLineOrdering
                        : DISPLAYCONFIG_SCANLINE_ORDERING_UNSPECIFIED,
                    targetAvailable = true,
                    statusFlags = 0
                },
                flags = DISPLAYCONFIG_PATH_ACTIVE
            });
        }

        paths = pathList.ToArray();
        modes = modeList.ToArray();
    }

    public static List<(uint Width, uint Height)> GetSupportedResolutions(string gdiDeviceName)
    {
        var seen = new HashSet<(uint Width, uint Height)>();
        int modeIndex = 0;

        while (true)
        {
            var dm = CreateDevMode();
            if (!EnumDisplaySettingsEx(gdiDeviceName, modeIndex++, ref dm, 0))
                break;

            if (dm.dmPelsWidth >= 640 && dm.dmPelsHeight >= 480)
            {
                seen.Add((dm.dmPelsWidth, dm.dmPelsHeight));
            }
        }

        return seen
            .OrderByDescending(r => (ulong)r.Width * r.Height)
            .ThenByDescending(r => r.Width)
            .ToList();
    }

    public static List<int> GetSupportedRefreshRates(string gdiDeviceName, uint targetWidth, uint targetHeight)
    {
        var rates = new HashSet<int>();
        int modeIndex = 0;

        while (true)
        {
            var dm = CreateDevMode();
            if (!EnumDisplaySettingsEx(gdiDeviceName, modeIndex++, ref dm, 0))
                break;

            if (dm.dmPelsWidth == targetWidth &&
                dm.dmPelsHeight == targetHeight &&
                dm.dmDisplayFrequency > 0)
            {
                rates.Add((int)dm.dmDisplayFrequency);
            }
        }

        return rates.OrderByDescending(r => r).ToList();
    }

    private static void RefineRefreshRate(string gdiDeviceName, uint targetWidth, uint targetHeight, double targetHz)
    {
        var current = CreateDevMode();
        if (!EnumDisplaySettingsEx(gdiDeviceName, ENUM_CURRENT_SETTINGS, ref current, 0))
            return;

        if (current.dmPelsWidth == targetWidth &&
            current.dmPelsHeight == targetHeight &&
            Math.Abs(current.dmDisplayFrequency - targetHz) <= 1.5)
        {
            return;
        }

        DEVMODE? bestMode = null;
        double bestDiff = double.MaxValue;
        int modeIndex = 0;

        while (true)
        {
            var dm = CreateDevMode();
            if (!EnumDisplaySettingsEx(gdiDeviceName, modeIndex++, ref dm, 0))
                break;

            if (dm.dmPelsWidth != targetWidth || dm.dmPelsHeight != targetHeight)
                continue;

            double diff = Math.Abs(dm.dmDisplayFrequency - targetHz);
            if (diff <= 1.5 && diff < bestDiff)
            {
                bestDiff = diff;
                bestMode = dm;
            }
        }

        if (bestMode.HasValue)
        {
            var apply = bestMode.Value;
            apply.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
            ChangeDisplaySettingsEx(gdiDeviceName, ref apply, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
        }
    }

    private static DEVMODE CreateDevMode() => new()
    {
        dmSize = (ushort)Marshal.SizeOf<DEVMODE>()
    };

    private static void QueryPaths(uint flags, out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int err = GetDisplayConfigBufferSizes(flags, out uint pathCount, out uint modeCount);
            if (err != ERROR_SUCCESS)
                throw new InvalidOperationException($"GetDisplayConfigBufferSizes fehlgeschlagen (Code {err}).");

            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new DISPLAYCONFIG_MODE_INFO[modeCount];

            err = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (err == ERROR_SUCCESS)
            {
                if (pathCount != paths.Length) Array.Resize(ref paths, (int)pathCount);
                if (modeCount != modes.Length) Array.Resize(ref modes, (int)modeCount);
                return;
            }
            if (err != ERROR_INSUFFICIENT_BUFFER)
                throw new InvalidOperationException($"QueryDisplayConfig fehlgeschlagen (Code {err}).");
        }

        throw new InvalidOperationException("QueryDisplayConfig Puffergröße konnte nicht stabil ermittelt werden.");
    }

    private static DISPLAYCONFIG_TARGET_DEVICE_NAME GetTargetDeviceName(LUID adapterId, uint targetId)
    {
        var req = new DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                adapterId = adapterId,
                id = targetId
            }
        };
        DisplayConfigGetDeviceInfo(ref req);
        return req;
    }

    private static string GetSourceDeviceName(LUID adapterId, uint sourceId)
    {
        var req = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                adapterId = adapterId,
                id = sourceId
            }
        };
        return DisplayConfigGetDeviceInfo(ref req) == ERROR_SUCCESS
            ? req.viewGdiDeviceName ?? string.Empty
            : string.Empty;
    }

    private static int GetSourceDpiPercent(LUID adapterId, uint sourceId)
    {
        var req = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>(),
                adapterId = adapterId,
                id = sourceId
            }
        };

        if (DisplayConfigGetDeviceInfo(ref req) != ERROR_SUCCESS)
            return 100;

        int recommendedIndex = -req.minScaleRel;
        int currentIndex = recommendedIndex + req.curScaleRel;
        if (currentIndex >= 0 && currentIndex < DpiScaleValues.Length)
            return DpiScaleValues[currentIndex];

        return 100;
    }

    private static void TrySetSourceDpiPercent(LUID adapterId, uint sourceId, int desiredPercent)
    {
        var getReq = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>(),
                adapterId = adapterId,
                id = sourceId
            }
        };

        if (DisplayConfigGetDeviceInfo(ref getReq) != ERROR_SUCCESS)
            return;

        int targetIndex = Array.IndexOf(DpiScaleValues, desiredPercent);
        if (targetIndex < 0)
            return;

        int recommendedIndex = -getReq.minScaleRel;
        int targetRel = targetIndex - recommendedIndex;
        targetRel = Math.Clamp(targetRel, getReq.minScaleRel, getReq.maxScaleRel);

        if (targetRel == getReq.curScaleRel)
            return;

        var setReq = new DISPLAYCONFIG_SOURCE_DPI_SCALE_SET
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>(),
                adapterId = adapterId,
                id = sourceId
            },
            scaleRel = targetRel
        };
        DisplayConfigSetDeviceInfo(ref setReq);
    }

    private static ConnectedMonitorInfo? FindMatchingConnected(
        List<ConnectedMonitorInfo> connected,
        MonitorConfig desired,
        HashSet<TargetKey> usedTargets)
    {
        bool IsFree(ConnectedMonitorInfo c) => !usedTargets.Contains(new TargetKey(c.AdapterId.ToUInt64(), c.TargetId));

        if (!string.IsNullOrWhiteSpace(desired.MonitorDevicePath))
        {
            var match = connected.FirstOrDefault(c => IsFree(c) &&
                string.Equals(c.MonitorDevicePath, desired.MonitorDevicePath, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        if (!string.IsNullOrWhiteSpace(desired.HardwareId))
        {
            var match = connected.FirstOrDefault(c => IsFree(c) &&
                string.Equals(c.HardwareId, desired.HardwareId, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        if (!string.IsNullOrWhiteSpace(desired.FriendlyName))
        {
            var match = connected.FirstOrDefault(c => IsFree(c) &&
                string.Equals(c.FriendlyName, desired.FriendlyName, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        return null;
    }

    private static MonitorConfig? FindMatchingConfig(List<MonitorConfig> configs, ConnectedMonitorInfo info)
    {
        if (!string.IsNullOrWhiteSpace(info.MonitorDevicePath))
        {
            var match = configs.FirstOrDefault(c =>
                string.Equals(c.MonitorDevicePath, info.MonitorDevicePath, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        if (!string.IsNullOrWhiteSpace(info.HardwareId))
        {
            var match = configs.FirstOrDefault(c =>
                string.Equals(c.HardwareId, info.HardwareId, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        if (!string.IsNullOrWhiteSpace(info.FriendlyName))
        {
            var match = configs.FirstOrDefault(c =>
                string.Equals(c.FriendlyName, info.FriendlyName, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        return null;
    }
}
