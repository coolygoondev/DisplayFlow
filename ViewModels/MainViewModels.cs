using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DisplayFlow.Models;

namespace DisplayFlow.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}

public class AudioDeviceOption
{
    public string? Id { get; init; }
    public string Name { get; init; } = string.Empty;

    public override string ToString() => Name;
}

public class WallpaperFitOption
{
    public int Value { get; init; }
    public string Label { get; init; } = string.Empty;

    public override string ToString() => Label;
}

public class MonitorItemViewModel : ObservableObject
{
    public MonitorConfig Model { get; }
    private readonly Action _onChanged;
    private readonly Action<MonitorItemViewModel> _onPrimaryRequested;
    private ImageSource? _thumbnail;

    public MonitorItemViewModel(
        MonitorConfig model,
        Action onChanged,
        Action<MonitorItemViewModel> onPrimaryRequested)
    {
        Model = model;
        _onChanged = onChanged;
        _onPrimaryRequested = onPrimaryRequested;
        LoadThumbnail();
    }

    public string FriendlyName => string.IsNullOrWhiteSpace(Model.FriendlyName) ? "Monitor" : Model.FriendlyName;
    public string HardwareId => Model.HardwareId;

    public bool IsActive
    {
        get => Model.IsActive;
        set
        {
            if (Model.IsActive == value) return;
            Model.IsActive = value;
            if (!value && Model.IsPrimary)
                Model.IsPrimary = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolutionSummary));
            _onChanged();
        }
    }

    public bool IsPrimary
    {
        get => Model.IsPrimary;
        set
        {
            if (value)
            {
                _onPrimaryRequested(this);
            }
            else if (Model.IsPrimary)
            {
                Model.IsPrimary = false;
                OnPropertyChanged();
                _onChanged();
            }
        }
    }

    internal void SetPrimaryInternal(bool value)
    {
        if (Model.IsPrimary == value) return;
        Model.IsPrimary = value;
        OnPropertyChanged(nameof(IsPrimary));
    }

    public uint Width
    {
        get => Model.Width;
        set
        {
            if (Model.Width == value) return;
            Model.Width = value;
            Model.CapturedTargetSignal = null; // manual override clears exact snapshot
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolutionSummary));
            _onChanged();
        }
    }

    public uint Height
    {
        get => Model.Height;
        set
        {
            if (Model.Height == value) return;
            Model.Height = value;
            Model.CapturedTargetSignal = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolutionSummary));
            _onChanged();
        }
    }

    public int RefreshRateHz
    {
        get => Model.RefreshRateRounded;
        set
        {
            int clamped = Math.Max(0, value);
            if (Model.RefreshRateRounded == clamped) return;
            Model.RefreshRateNumerator = (uint)clamped;
            Model.RefreshRateDenominator = 1;
            Model.CapturedTargetSignal = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolutionSummary));
            _onChanged();
        }
    }

    public int PositionX
    {
        get => Model.PositionX;
        set
        {
            if (Model.PositionX == value) return;
            Model.PositionX = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PositionSummary));
            _onChanged();
        }
    }

    public int PositionY
    {
        get => Model.PositionY;
        set
        {
            if (Model.PositionY == value) return;
            Model.PositionY = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PositionSummary));
            _onChanged();
        }
    }

    public int DpiPercent
    {
        get => Model.DpiPercent;
        set
        {
            int clamped = value <= 0 ? 0 : Math.Clamp(value, 100, 500);
            if (Model.DpiPercent == clamped) return;
            Model.DpiPercent = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DpiPercentText));
            OnPropertyChanged(nameof(ResolutionSummary));
            _onChanged();
        }
    }

    public IReadOnlyList<string> ResolutionPresets
    {
        get
        {
            List<(uint W, uint H)> list = [];

            if (Model.SupportedResolutions.Count > 0)
            {
                foreach (var entry in Model.SupportedResolutions)
                {
                    var parts = entry.Split(['x', 'X', '×'], StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && uint.TryParse(parts[0], out uint w) && uint.TryParse(parts[1], out uint h))
                        list.Add((w, h));
                }
            }

            if (list.Count == 0)
            {
                var (maxW, maxH) = EffectiveMaxResolution;
                ulong maxArea = (ulong)maxW * maxH;
                (uint W, uint H)[] common =
                [
                    (3840, 2160), (3440, 1440), (2560, 1440), (2560, 1080),
                    (1920, 1200), (1920, 1080), (1600, 900), (1280, 720)
                ];
                foreach (var r in common)
                {
                    if ((ulong)r.W * r.H <= maxArea && r.W <= maxW && r.H <= maxH)
                        list.Add(r);
                }
                if (maxW > 0 && maxH > 0 && !list.Contains((maxW, maxH)))
                    list.Add((maxW, maxH));
            }

            list = list
                .Distinct()
                .OrderByDescending(r => (ulong)r.W * r.H)
                .ThenByDescending(r => r.W)
                .ToList();

            if (list.Count == 0)
                return ["1920×1080 ★"];

            var best = list[0];
            return list
                .Select(r => r == best ? $"{r.W}×{r.H} ★" : $"{r.W}×{r.H}")
                .ToList();
        }
    }

    public (uint Width, uint Height) EffectiveMaxResolution
    {
        get
        {
            if (Model.MaxWidth > 0 && Model.MaxHeight > 0)
                return (Model.MaxWidth, Model.MaxHeight);
            if (Model.Width > 0 && Model.Height > 0)
                return (Model.Width, Model.Height);
            return (1920, 1080);
        }
    }

    public IReadOnlyList<string> RefreshRatePresets
    {
        get
        {
            int maxHz = EffectiveMaxRefreshRateHz;
            List<int> rates;

            if (Model.SupportedRefreshRates.Count > 0)
            {
                rates = Model.SupportedRefreshRates
                    .Where(r => r > 0 && r <= maxHz)
                    .Distinct()
                    .OrderByDescending(r => r)
                    .ToList();
            }
            else
            {
                int[] common = [240, 200, 180, 165, 144, 120, 100, 75, 60, 59];
                rates = common.Where(r => r <= maxHz).ToList();
                if (!rates.Contains(maxHz))
                    rates.Insert(0, maxHz);
                if (Model.RefreshRateRounded > 0 && Model.RefreshRateRounded <= maxHz && !rates.Contains(Model.RefreshRateRounded))
                    rates.Add(Model.RefreshRateRounded);
                rates = rates.Distinct().OrderByDescending(r => r).ToList();
            }

            if (rates.Count == 0 && maxHz > 0)
                rates = [maxHz];

            return rates
                .Select(r => r == rates[0] ? $"{r} Hz ★" : $"{r} Hz")
                .ToList();
        }
    }

    public int EffectiveMaxRefreshRateHz
    {
        get
        {
            if (Model.MaxRefreshRateHz > 0)
                return Model.MaxRefreshRateHz;
            if (Model.SupportedRefreshRates.Count > 0)
                return Model.SupportedRefreshRates.Max();
            if (Model.RefreshRateRounded > 0)
                return Model.RefreshRateRounded;
            return 60;
        }
    }

    public void UpdateCapabilities(
        int maxHz,
        List<int> supportedRates,
        uint maxWidth,
        uint maxHeight,
        List<string> supportedResolutions,
        bool supportsHdr,
        bool supportsWcg)
    {
        if (maxHz > 0)
            Model.MaxRefreshRateHz = maxHz;
        if (supportedRates.Count > 0)
            Model.SupportedRefreshRates = [.. supportedRates];
        if (maxWidth > 0 && maxHeight > 0)
        {
            Model.MaxWidth = maxWidth;
            Model.MaxHeight = maxHeight;
        }
        if (supportedResolutions.Count > 0)
            Model.SupportedResolutions = [.. supportedResolutions];

        Model.SupportsHdr = supportsHdr;
        Model.SupportsWcg = supportsWcg;
        if (!supportsHdr) Model.HdrEnabled = false;
        if (!supportsWcg) Model.WcgEnabled = false;

        OnPropertyChanged(nameof(ResolutionPresets));
        OnPropertyChanged(nameof(ResolutionText));
        OnPropertyChanged(nameof(RefreshRatePresets));
        OnPropertyChanged(nameof(RefreshRateText));
        OnPropertyChanged(nameof(SupportsHdr));
        OnPropertyChanged(nameof(SupportsWcg));
        OnPropertyChanged(nameof(HdrEnabled));
        OnPropertyChanged(nameof(WcgEnabled));
    }

    public static IReadOnlyList<string> DpiPresets { get; } =
    [
        "100%", "125%", "150%", "175%", "200%", "225%", "250%"
    ];

    public string ResolutionText
    {
        get
        {
            if (Model.Width == 0 || Model.Height == 0)
                return string.Empty;
            var (maxW, maxH) = EffectiveMaxResolution;
            return Model.Width == maxW && Model.Height == maxH
                ? $"{Model.Width}×{Model.Height} ★"
                : $"{Model.Width}×{Model.Height}";
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var clean = value.Replace("★", string.Empty).Trim();
            var parts = clean.Split(['x', 'X', '×', '*', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 &&
                uint.TryParse(parts[0].Trim(), out uint w) &&
                uint.TryParse(parts[1].Trim(), out uint h) &&
                w >= 320 && h >= 200)
            {
                var (maxW, maxH) = EffectiveMaxResolution;
                if (maxW > 0 && maxH > 0 && (w > maxW || h > maxH))
                {
                    w = maxW;
                    h = maxH;
                }

                Model.Width = w;
                Model.Height = h;
                Model.CapturedTargetSignal = null;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Width));
                OnPropertyChanged(nameof(Height));
                OnPropertyChanged(nameof(ResolutionSummary));
                _onChanged();
            }
        }
    }

    public string RefreshRateText
    {
        get
        {
            int hz = Model.RefreshRateRounded;
            if (hz <= 0) return string.Empty;
            int max = EffectiveMaxRefreshRateHz;
            return hz == max ? $"{hz} Hz ★" : $"{hz} Hz";
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var digits = new string(value.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out int hz) && hz > 0)
            {
                int max = EffectiveMaxRefreshRateHz;
                if (max > 0 && hz > max)
                    hz = max; // Cap to monitor's real maximum refresh rate

                RefreshRateHz = hz;
                OnPropertyChanged();
            }
        }
    }

    public string DpiPercentText
    {
        get => Model.DpiPercent > 0 ? $"{Model.DpiPercent}%" : "100%";
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var digits = new string(value.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out int dpi) && dpi >= 100)
            {
                DpiPercent = dpi;
                OnPropertyChanged();
            }
        }
    }

    public bool SupportsHdr => Model.SupportsHdr;
    public bool SupportsWcg => Model.SupportsWcg;

    public bool HdrEnabled
    {
        get => Model.HdrEnabled;
        set
        {
            if (Model.HdrEnabled == value) return;
            Model.HdrEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolutionSummary));
            _onChanged();
        }
    }

    public bool WcgEnabled
    {
        get => Model.WcgEnabled;
        set
        {
            if (Model.WcgEnabled == value) return;
            Model.WcgEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolutionSummary));
            _onChanged();
        }
    }

    public string? WallpaperPath
    {
        get => Model.WallpaperPath;
        set
        {
            if (Model.WallpaperPath == value) return;
            Model.WallpaperPath = value;
            LoadThumbnail();
            OnPropertyChanged();
            OnPropertyChanged(nameof(WallpaperFileName));
            OnPropertyChanged(nameof(HasWallpaper));
            _onChanged();
        }
    }

    public bool HasWallpaper => !string.IsNullOrWhiteSpace(Model.WallpaperPath);

    public string WallpaperFileName =>
        string.IsNullOrWhiteSpace(Model.WallpaperPath)
            ? "Kein eigenes Bild ausgewählt"
            : Path.GetFileName(Model.WallpaperPath);

    public ImageSource? WallpaperThumbnail => _thumbnail;

    public string ResolutionSummary
    {
        get
        {
            if (Model.Width == 0 || Model.Height == 0)
                return "Auflösung nicht erfasst";
            string dpi = Model.DpiPercent > 0 ? $" • DPI: {Model.DpiPercent}%" : string.Empty;
            string hz = Model.RefreshRateRounded > 0 ? $" • {Model.RefreshRateRounded} Hz" : string.Empty;
            string colorFlags = string.Empty;
            if (Model.HdrEnabled) colorFlags += " • HDR";
            if (Model.WcgEnabled) colorFlags += " • WCG";
            return $"Auflösung: {Model.Width}×{Model.Height}{hz}{dpi}{colorFlags}";
        }
    }

    public string PositionSummary => $"Position: ({Model.PositionX}, {Model.PositionY})";

    public void NotifyPositionChanged()
    {
        OnPropertyChanged(nameof(PositionX));
        OnPropertyChanged(nameof(PositionY));
        OnPropertyChanged(nameof(PositionSummary));
    }

    private void LoadThumbnail()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(Model.WallpaperPath) && File.Exists(Model.WallpaperPath))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 160;
                bi.UriSource = new Uri(Path.GetFullPath(Model.WallpaperPath), UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                _thumbnail = bi;
            }
            else
            {
                _thumbnail = null;
            }
        }
        catch
        {
            _thumbnail = null;
        }
        OnPropertyChanged(nameof(WallpaperThumbnail));
    }
}

public class ProfileItemViewModel : ObservableObject
{
    public DisplayProfile Model { get; }
    private bool _isCurrentlyActive;
    private int _layoutVersion;
    private readonly Action _onDirty;

    public ObservableCollection<MonitorItemViewModel> Monitors { get; } = [];
    public ObservableCollection<MonitorItemViewModel> ActiveMonitors { get; } = [];

    public ProfileItemViewModel(DisplayProfile model, bool isActive, Action onDirty)
    {
        Model = model;
        _isCurrentlyActive = isActive;
        _onDirty = onDirty;
        RebuildMonitorViewModels();
    }

    public string Id => Model.Id;

    public string Name
    {
        get => Model.Name;
        set
        {
            if (Model.Name == value) return;
            Model.Name = value;
            OnPropertyChanged();
            _onDirty();
        }
    }

    public string Description
    {
        get => Model.Description;
        set
        {
            if (Model.Description == value) return;
            Model.Description = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasDescription));
            _onDirty();
        }
    }

    public bool HasDescription => !string.IsNullOrWhiteSpace(Model.Description);
    public bool IsDefault => Model.IsDefault;

    public bool IsDefaultFlag
    {
        get => Model.IsDefault;
        set
        {
            if (Model.IsDefault == value) return;
            Model.IsDefault = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDefault));
            _onDirty();
        }
    }

    public bool IsCurrentlyActive
    {
        get => _isCurrentlyActive;
        set => SetField(ref _isCurrentlyActive, value);
    }

    public string HotkeyDisplay => Model.Hotkey.ToDisplayString();
    public bool HasHotkey => !Model.Hotkey.IsEmpty;

    public string? DesktopFolderPath
    {
        get => Model.DesktopFolderPath;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (string.Equals(Model.DesktopFolderPath, normalized, StringComparison.Ordinal)) return;
            Model.DesktopFolderPath = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCustomDesktopFolder));
            OnPropertyChanged(nameof(DesktopFolderDisplay));
            _onDirty();
        }
    }

    public bool HasCustomDesktopFolder => !string.IsNullOrWhiteSpace(Model.DesktopFolderPath);

    public string DesktopFolderDisplay =>
        string.IsNullOrWhiteSpace(Model.DesktopFolderPath)
            ? "Standard-Desktop (unverändert)"
            : Model.DesktopFolderPath;

    public string AudioOutputDisplay =>
        string.IsNullOrWhiteSpace(Model.Audio.OutputDeviceName)
            ? "Nicht ändern"
            : Model.Audio.OutputDeviceName;

    public string AudioInputDisplay =>
        string.IsNullOrWhiteSpace(Model.Audio.InputDeviceName)
            ? "Nicht ändern"
            : Model.Audio.InputDeviceName;

    public void RefreshAllBindings()
    {
        RebuildMonitorViewModels();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(IsDefault));
        OnPropertyChanged(nameof(IsDefaultFlag));
        OnPropertyChanged(nameof(HotkeyDisplay));
        OnPropertyChanged(nameof(HasHotkey));
        OnPropertyChanged(nameof(DesktopFolderPath));
        OnPropertyChanged(nameof(HasCustomDesktopFolder));
        OnPropertyChanged(nameof(DesktopFolderDisplay));
        OnPropertyChanged(nameof(AudioOutputDisplay));
        OnPropertyChanged(nameof(AudioInputDisplay));
        NotifyLayoutChanged();
    }

    public IEnumerable<MonitorConfig> MonitorModels => Model.Monitors;

    public int LayoutVersion
    {
        get => _layoutVersion;
        private set => SetField(ref _layoutVersion, value);
    }

    public string DisplayCountSummary
    {
        get
        {
            int active = Model.Monitors.Count(m => m.IsActive);
            int total = Model.Monitors.Count;
            return $"{active}/{total} Displays";
        }
    }

    public void SetHotkey(uint modifiers, uint virtualKey)
    {
        Model.Hotkey.Modifiers = modifiers;
        Model.Hotkey.VirtualKey = virtualKey;
        OnPropertyChanged(nameof(HotkeyDisplay));
        OnPropertyChanged(nameof(HasHotkey));
        _onDirty();
    }

    public void ClearHotkey()
    {
        Model.Hotkey.Clear();
        OnPropertyChanged(nameof(HotkeyDisplay));
        OnPropertyChanged(nameof(HasHotkey));
        _onDirty();
    }

    public void ReplaceMonitors(List<MonitorConfig> newMonitors)
    {
        Model.Monitors = newMonitors;
        RebuildMonitorViewModels();
        NotifyLayoutChanged();
        _onDirty();
    }

    public void RebuildMonitorViewModels()
    {
        Monitors.Clear();
        foreach (var mon in Model.Monitors)
        {
            Monitors.Add(new MonitorItemViewModel(mon, OnMonitorChanged, OnPrimaryRequested));
        }
        RefreshActiveMonitors();
        OnPropertyChanged(nameof(MonitorModels));
    }

    private void OnPrimaryRequested(MonitorItemViewModel selected)
    {
        if (!selected.IsActive)
            selected.Model.IsActive = true;

        foreach (var m in Monitors)
        {
            m.SetPrimaryInternal(ReferenceEquals(m, selected));
        }

        // Normalize coordinates around newly selected primary
        int offX = selected.Model.PositionX;
        int offY = selected.Model.PositionY;
        if (offX != 0 || offY != 0)
        {
            foreach (var m in Monitors.Where(x => x.IsActive))
            {
                m.Model.PositionX -= offX;
                m.Model.PositionY -= offY;
            }
        }

        NotifyLayoutChanged();
        _onDirty();
    }

    private void OnMonitorChanged()
    {
        // Ensure at least one active monitor stays Primary
        var active = Monitors.Where(m => m.IsActive).ToList();
        if (active.Count > 0 && !active.Any(m => m.IsPrimary))
        {
            active[0].SetPrimaryInternal(true);
        }

        RefreshActiveMonitors();
        NotifyLayoutChanged();
        _onDirty();
    }

    private void RefreshActiveMonitors()
    {
        ActiveMonitors.Clear();
        foreach (var m in Monitors.Where(m => m.IsActive))
            ActiveMonitors.Add(m);
    }

    public void NotifyLayoutChanged()
    {
        LayoutVersion++;
        OnPropertyChanged(nameof(DisplayCountSummary));
        OnPropertyChanged(nameof(MonitorModels));
    }

    public void NotifyPositionsFromModel()
    {
        foreach (var m in Monitors)
            m.NotifyPositionChanged();
        OnPropertyChanged(nameof(MonitorModels));
    }
}
