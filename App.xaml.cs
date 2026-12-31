using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using DisplayFlow.Models;
using DisplayFlow.Native;
using DisplayFlow.Services;
using DisplayFlow.Views;
using Application = System.Windows.Application;

namespace DisplayFlow;

public partial class App : Application
{
    private const string MutexName = @"Local\DisplayFlow_SingleInstance_v1";
    private const string ShowEventName = @"Local\DisplayFlow_ShowWindow_Event";
    private const string ApplyEventName = @"Local\DisplayFlow_ApplyProfile_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private EventWaitHandle? _applyProfileEvent;
    private RegisteredWaitHandle? _registeredWait;
    private RegisteredWaitHandle? _registeredApplyWait;

    private ConfigService? _configService;
    private AppConfig? _config;
    private DisplayService? _displayService;
    private WallpaperService? _wallpaperService;
    private AudioService? _audioService;
    private DesktopFolderService? _desktopFolderService;
    private DesktopIconPositionService? _iconPositionService;
    private ProfileOrchestrator? _orchestrator;
    private AutostartService? _autostartService;
    private HotkeyService? _hotkeyService;
    private TrayIconService? _trayIconService;
    private MainWindow? _mainWindow;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Read-only self-test mode (does NOT touch display config, wallpaper, audio, or registry)
        var verifyArg = e.Args.FirstOrDefault(a => a.StartsWith("--verify", StringComparison.OrdinalIgnoreCase));
        if (verifyArg != null)
        {
            string? reportPath = null;
            int eq = verifyArg.IndexOf('=');
            if (eq > 0)
                reportPath = verifyArg[(eq + 1)..].Trim('"');

            int exitCode = RunReadOnlyVerify(reportPath);
            Shutdown(exitCode);
            return;
        }

        // Offscreen UI screenshot generator (renders real WPF windows with clean demo profiles)
        var shotArg = e.Args.FirstOrDefault(a => a.StartsWith("--capture-screenshots=", StringComparison.OrdinalIgnoreCase));
        if (shotArg != null)
        {
            string outDir = shotArg["--capture-screenshots=".Length..].Trim('"');
            int exitCode = CaptureDemoScreenshots(outDir);
            Shutdown(exitCode);
            return;
        }

        // Icon layout dump helper
        var dumpIconsArg = e.Args.FirstOrDefault(a => a.StartsWith("--dump-icons=", StringComparison.OrdinalIgnoreCase));
        if (dumpIconsArg != null)
        {
            string outPath = dumpIconsArg[("--dump-icons=".Length)..].Trim('"');
            var svc = new DesktopIconPositionService();
            var entries = svc.CaptureCurrentPositions();
            File.WriteAllText(outPath, System.Text.Json.JsonSerializer.Serialize(entries, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Shutdown(0);
            return;
        }

        // Icon layout restore helper (restores icon_layouts/<id>.json)
        var restoreIconsArg = e.Args.FirstOrDefault(a => a.StartsWith("--restore-icons=", StringComparison.OrdinalIgnoreCase));
        if (restoreIconsArg != null)
        {
            string profileId = restoreIconsArg[("--restore-icons=".Length)..].Trim('"');
            var svc = new DesktopIconPositionService();
            await svc.RestorePositionsAsync(profileId, waitForShellMs: 2000);
            Shutdown(0);
            return;
        }

        // Single icon placement helper (used by SearchFlow drag-to-desktop)
        var placeIconArg = e.Args.FirstOrDefault(a => a.StartsWith("--place-icon=", StringComparison.OrdinalIgnoreCase));
        if (placeIconArg != null)
        {
            var payload = placeIconArg[("--place-icon=".Length)..].Trim('"');
            var parts = payload.Split('|');
            if (parts.Length == 3 && int.TryParse(parts[1], out int sx) && int.TryParse(parts[2], out int sy))
            {
                var svc = new DesktopIconPositionService();
                await svc.PlaceSingleIconAsync(parts[0], sx, sy);
            }
            Shutdown(0);
            return;
        }

        // Direct profile apply CLI support (used by SearchFlow)
        var applyArg = e.Args.FirstOrDefault(a => a.StartsWith("--apply-profile=", StringComparison.OrdinalIgnoreCase));
        string? requestedProfile = applyArg != null ? applyArg["--apply-profile=".Length..].Trim('"') : null;

        // Single-instance guard
        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            if (!string.IsNullOrWhiteSpace(requestedProfile))
            {
                try
                {
                    var cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayFlow");
                    Directory.CreateDirectory(cfgDir);
                    File.WriteAllText(Path.Combine(cfgDir, "pending_apply.txt"), requestedProfile);
                    using var applyEvt = EventWaitHandle.OpenExisting(ApplyEventName);
                    applyEvt.Set();
                }
                catch
                {
                    // Fallback: ignore if running instance is exiting
                }
            }
            else
            {
                try
                {
                    using var evt = EventWaitHandle.OpenExisting(ShowEventName);
                    evt.Set();
                }
                catch
                {
                    // Existing instance may still be initializing
                }
            }
            Shutdown(0);
            return;
        }

        if (!string.IsNullOrWhiteSpace(requestedProfile))
        {
            var cfgSvc = new ConfigService();
            var cfg = cfgSvc.Load();
            var target = cfg.Profiles.FirstOrDefault(p =>
                string.Equals(p.Id, requestedProfile, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Name, requestedProfile, StringComparison.OrdinalIgnoreCase));
            if (target != null)
            {
                var orch = new ProfileOrchestrator(
                    new DisplayService(),
                    new WallpaperService(),
                    new AudioService(),
                    new DesktopFolderService(),
                    new DesktopIconPositionService(cfgSvc.ConfigDirectory),
                    cfgSvc,
                    cfg);
                await orch.ApplyProfileAsync(target);
            }
            Shutdown(target != null ? 0 : 1);
            return;
        }

        _showWindowEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ShowEventName);
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _showWindowEvent,
            (_, _) => Dispatcher.Invoke(() => _mainWindow?.ShowAndFocus()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _applyProfileEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ApplyEventName);
        _registeredApplyWait = ThreadPool.RegisterWaitForSingleObject(
            _applyProfileEvent,
            (_, _) => Dispatcher.Invoke(async () => await HandlePendingApplyAsync()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        bool isAutostart = e.Args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        _configService = new ConfigService();
        _config = _configService.Load();
        _displayService = new DisplayService();
        _wallpaperService = new WallpaperService();
        _audioService = new AudioService();
        _desktopFolderService = new DesktopFolderService();
        _iconPositionService = new DesktopIconPositionService(_configService.ConfigDirectory);
        _desktopFolderService.EnsureDefaultDesktopFolder(_config);
        _configService.Save(_config);
        _orchestrator = new ProfileOrchestrator(_displayService, _wallpaperService, _audioService, _desktopFolderService, _iconPositionService, _configService, _config);
        _autostartService = new AutostartService();
        _hotkeyService = new HotkeyService();
        _trayIconService = new TrayIconService();

        _trayIconService.OpenRequested += () => Dispatcher.Invoke(() => _mainWindow?.ShowAndFocus());
        _trayIconService.ExitRequested += () => Dispatcher.Invoke(ExitApp);
        _trayIconService.ProfileSelected += profileId => Dispatcher.Invoke(async () => await ApplyProfileByIdAsync(profileId));

        _hotkeyService.HotkeyTriggered += profileId => Dispatcher.Invoke(async () => await ApplyProfileByIdAsync(profileId));
        _hotkeyService.RegisterProfiles(_config.Profiles);
        _trayIconService.UpdateMenu(_config.Profiles, _config.LastActiveProfileId);

        _mainWindow = new MainWindow(
            _config,
            _configService,
            _displayService,
            _audioService,
            _desktopFolderService,
            _orchestrator,
            _autostartService,
            _hotkeyService,
            _trayIconService);
        MainWindow = _mainWindow;

        if (!startMinimized && !(isAutostart && _config.StartMinimized))
        {
            _mainWindow.Show();
        }

        if (_config.ApplyLastProfileOnStartup && (isAutostart || !string.IsNullOrWhiteSpace(_config.StartupProfileId)))
        {
            var targetId = !string.IsNullOrWhiteSpace(_config.StartupProfileId)
                ? _config.StartupProfileId
                : _config.LastActiveProfileId;

            if (!string.IsNullOrWhiteSpace(targetId))
            {
                await Task.Delay(isAutostart ? 1500 : 300);
                await ApplyProfileByIdAsync(targetId);
            }
        }
    }

    private async Task HandlePendingApplyAsync()
    {
        if (_configService == null || _config == null) return;
        var pendingPath = Path.Combine(_configService.ConfigDirectory, "pending_apply.txt");
        if (!File.Exists(pendingPath)) return;

        string requested;
        try
        {
            requested = File.ReadAllText(pendingPath).Trim();
            File.Delete(pendingPath);
        }
        catch
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(requested)) return;
        var profile = _config.Profiles.FirstOrDefault(p =>
            string.Equals(p.Id, requested, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Name, requested, StringComparison.OrdinalIgnoreCase));
        if (profile != null && _orchestrator != null)
            await _orchestrator.ApplyProfileAsync(profile);
    }

    private async Task ApplyProfileByIdAsync(string profileId)
    {
        if (_config == null || _orchestrator == null) return;
        var profile = _config.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (profile != null)
            await _orchestrator.ApplyProfileAsync(profile);
    }

    private void ExitApp()
    {
        _mainWindow?.AllowExit();
        _mainWindow?.Close();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _registeredApplyWait?.Unregister(null);
        _applyProfileEvent?.Dispose();
        _registeredWait?.Unregister(null);
        _showWindowEvent?.Dispose();
        _hotkeyService?.Dispose();
        _trayIconService?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private int RunReadOnlyVerify(string? reportPath)
    {
        var sb = new StringBuilder();
        bool allOk = true;

        void Check(string label, bool ok, string detail)
        {
            sb.AppendLine($"[{(ok ? "OK" : "FAIL")}] {label}: {detail}");
            if (!ok) allOk = false;
        }

        sb.AppendLine($"DisplayFlow Read-Only Verification ({DateTime.Now:yyyy-MM-dd HH:mm:ss})");
        sb.AppendLine("==============================================================");

        // 1. Win32 Struct sizes
        int luidSize = Marshal.SizeOf<DisplayConfigInterop.LUID>();
        int sourceInfoSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_PATH_SOURCE_INFO>();
        int targetInfoSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_PATH_TARGET_INFO>();
        int pathInfoSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_PATH_INFO>();
        int modeInfoSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_MODE_INFO>();
        int targetNameSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_TARGET_DEVICE_NAME>();
        int sourceNameSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
        int dpiGetSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>();
        int dpiSetSize = Marshal.SizeOf<DisplayConfigInterop.DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>();

        Check("Struct LUID", luidSize == 8, $"{luidSize} bytes (expected 8)");
        Check("Struct PATH_SOURCE_INFO", sourceInfoSize == 20, $"{sourceInfoSize} bytes (expected 20)");
        Check("Struct PATH_TARGET_INFO", targetInfoSize == 48, $"{targetInfoSize} bytes (expected 48)");
        Check("Struct PATH_INFO", pathInfoSize == 72, $"{pathInfoSize} bytes (expected 72)");
        Check("Struct MODE_INFO", modeInfoSize == 64, $"{modeInfoSize} bytes (expected 64)");
        Check("Struct TARGET_DEVICE_NAME", targetNameSize == 420, $"{targetNameSize} bytes (expected 420)");
        Check("Struct SOURCE_DEVICE_NAME", sourceNameSize == 84, $"{sourceNameSize} bytes (expected 84)");
        Check("Struct DPI_SCALE_GET", dpiGetSize == 32, $"{dpiGetSize} bytes (expected 32)");
        Check("Struct DPI_SCALE_SET", dpiSetSize == 24, $"{dpiSetSize} bytes (expected 24)");

        // 2. Display CCD enumeration
        var displayService = new DisplayService();
        try
        {
            var monitors = displayService.GetConnectedMonitors();
            Check("QueryDisplayConfig", monitors.Count > 0, $"{monitors.Count} connected monitor(s) found");
            foreach (var m in monitors)
            {
                sb.AppendLine($"  - {m.FriendlyName} | HwId={m.HardwareId} | Active={m.IsActive} | Primary={m.IsPrimary} | {m.Width}x{m.Height}@{m.RefreshRateNumerator}/{m.RefreshRateDenominator} | Pos=({m.PositionX},{m.PositionY}) | DPI={m.DpiPercent}% | Path={m.MonitorDevicePath}");
            }
        }
        catch (Exception ex)
        {
            Check("QueryDisplayConfig", false, ex.Message);
        }

        // 3. IDesktopWallpaper COM
        var wallpaperService = new WallpaperService();
        try
        {
            var paths = wallpaperService.GetWallpaperMonitorPaths();
            Check("IDesktopWallpaper COM", true, $"{paths.Count} shell monitor path(s)");
            foreach (var p in paths)
                sb.AppendLine($"  - {p}");
        }
        catch (Exception ex)
        {
            Check("IDesktopWallpaper COM", false, ex.Message);
        }

        // 4. Core Audio enumeration & PolicyConfig instantiation
        var audioService = new AudioService();
        try
        {
            var outputs = audioService.GetAudioDevices(capture: false);
            var inputs = audioService.GetAudioDevices(capture: true);
            Check("CoreAudio Outputs", true, $"{outputs.Count} active output device(s)");
            foreach (var d in outputs)
                sb.AppendLine($"  - [OUT]{(d.IsDefault ? " *" : "  ")} {d.Name}");
            Check("CoreAudio Inputs", true, $"{inputs.Count} active input device(s)");
            foreach (var d in inputs)
                sb.AppendLine($"  - [IN] {(d.IsDefault ? " *" : "  ")} {d.Name}");
        }
        catch (Exception ex)
        {
            Check("CoreAudio Enumeration", false, ex.Message);
        }

        bool policyOk = audioService.CanInstantiatePolicyConfig(out var policyErr);
        Check("IPolicyConfig COM", policyOk, policyOk ? "Instantiated successfully (read-only check)" : (policyErr ?? "Unknown error"));

        // 5. Desktop KnownFolder read-only check
        var desktopFolderService = new DesktopFolderService();
        try
        {
            var currentDesktop = desktopFolderService.GetCurrentDesktopFolder();
            Check("SHGetKnownFolderPath(Desktop)", !string.IsNullOrWhiteSpace(currentDesktop) && Directory.Exists(currentDesktop), currentDesktop);
        }
        catch (Exception ex)
        {
            Check("SHGetKnownFolderPath(Desktop)", false, ex.Message);
        }

        // 5b. Desktop icon positions read-only check
        var iconPosService = new DesktopIconPositionService(Path.Combine(Path.GetTempPath(), "DisplayFlowVerifyTmp"));
        try
        {
            var icons = iconPosService.CaptureCurrentPositions();
            Check("SysListView32 Icon Positions", icons.Count >= 0, $"{icons.Count} desktop icon(s) read (read-only)");
        }
        catch (Exception ex)
        {
            Check("SysListView32 Icon Positions", false, ex.Message);
        }

        // 6. Config roundtrip
        try
        {
            var seed = ConfigService.CreateDefaultConfig();
            seed.DefaultDesktopFolderPath = @"C:\Users\Test\Desktop";
            seed.Profiles.Add(new DisplayProfile
            {
                Name = "Secondary",
                DesktopFolderPath = @"C:\Users\Test\Desktop_Alt"
            });
            var json = ConfigService.SerializeToJson(seed);
            var restored = ConfigService.DeserializeFromJson(json);
            bool roundtripOk = restored != null &&
                               restored.Profiles.Count == 2 &&
                               restored.Profiles[0].Name == "Desktop" &&
                               restored.Profiles[1].Name == "Secondary" &&
                               restored.DefaultDesktopFolderPath == @"C:\Users\Test\Desktop" &&
                               restored.Profiles[1].DesktopFolderPath == @"C:\Users\Test\Desktop_Alt";
            Check("Config Roundtrip", roundtripOk, $"Profiles: {string.Join(", ", restored?.Profiles.Select(p => p.Name) ?? [])}");
        }
        catch (Exception ex)
        {
            Check("Config Roundtrip", false, ex.Message);
        }

        // 7. XAML MainWindow instantiation check (no .Show())
        try
        {
            var cfgService = new ConfigService(Path.Combine(Path.GetTempPath(), "DisplayFlowVerifyTmp"));
            var seedCfg = ConfigService.CreateDefaultConfig();
            var orch = new ProfileOrchestrator(displayService, wallpaperService, audioService, desktopFolderService, iconPosService, cfgService, seedCfg);
            using var hk = new HotkeyService();
            using var tray = new TrayIconService();
            var auto = new AutostartService();
            var win = new MainWindow(seedCfg, cfgService, displayService, audioService, desktopFolderService, orch, auto, hk, tray);
            var editWin = new EditProfileWindow(seedCfg.Profiles[0], isCurrentlyActive: true, seedCfg, displayService, audioService, desktopFolderService);
            var settingsWin = new SettingsWindow(seedCfg, cfgService, auto);
            settingsWin.Close();
            editWin.Close();
            win.AllowExit();
            win.Close();
            Check("MainWindow + EditProfileWindow + SettingsWindow XAML Load", true, "Constructed and closed without exceptions");
        }
        catch (Exception ex)
        {
            Check("MainWindow XAML Load", false, ex.ToString());
        }

        sb.AppendLine($"RESULT: {(allOk ? "PASS" : "FAIL")}");

        var output = sb.ToString();
        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            var dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, output, Encoding.UTF8);
        }

        return allOk ? 0 : 1;
    }

    private static int CaptureDemoScreenshots(string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);

            var tmpDir = Path.Combine(Path.GetTempPath(), "DisplayFlowShotTmp");
            var cfgService = new ConfigService(tmpDir);
            var displayService = new DisplayService();
            var wallpaperService = new WallpaperService();
            var audioService = new AudioService();
            var desktopFolderService = new DesktopFolderService();
            var iconPosService = new DesktopIconPositionService(tmpDir);

            var desktopProfile = new DisplayProfile
            {
                Name = "Desktop",
                Description = "27\" QHD (Primary) + 24\" FHD secondary display",
                IsDefault = true,
                DesktopFolderPath = @"C:\Users\You\Desktop",
                Monitors =
                [
                    new MonitorConfig { FriendlyName = "Main QHD 27\"", HardwareId = "DISP001", IsActive = true, IsPrimary = true, Width = 2560, Height = 1440, RefreshRateNumerator = 165, RefreshRateDenominator = 1, PositionX = 0, PositionY = 0, DpiPercent = 100, SupportedRefreshRates = [165, 144, 120, 60], MaxRefreshRateHz = 165, SupportedResolutions = ["2560x1440", "1920x1080"], SupportsHdr = true, HdrEnabled = false },
                    new MonitorConfig { FriendlyName = "Secondary 24\"", HardwareId = "DISP002", IsActive = true, IsPrimary = false, Width = 1920, Height = 1080, RefreshRateNumerator = 60, RefreshRateDenominator = 1, PositionX = 2560, PositionY = 0, DpiPercent = 100, SupportedRefreshRates = [60], MaxRefreshRateHz = 60, SupportedResolutions = ["1920x1080"] },
                    new MonitorConfig { FriendlyName = "Ultrawide 34\"", HardwareId = "DISP003", IsActive = false, IsPrimary = false, Width = 3440, Height = 1440, RefreshRateNumerator = 200, RefreshRateDenominator = 1, PositionX = 4480, PositionY = 0, DpiPercent = 100, SupportedRefreshRates = [200, 144, 120, 60], MaxRefreshRateHz = 200, SupportedResolutions = ["3440x1440", "2560x1440"], SupportsHdr = true, HdrEnabled = true }
                ],
                Audio = new AudioProfileConfig
                {
                    OutputDeviceName = "Studio Headphones (USB Audio)",
                    InputDeviceName = "Desk Microphone (USB Audio)"
                }
            };

            var rigProfile = new DisplayProfile
            {
                Name = "Gaming / Rig",
                Description = "34\" Ultrawide 200 Hz HDR (Primary) + secondary audio",
                IsDefault = false,
                DesktopFolderPath = @"C:\Users\You\Desktop_Gaming",
                Hotkey = new HotkeyConfig { Modifiers = 0x0003, VirtualKey = 0x32 },
                Monitors =
                [
                    new MonitorConfig { FriendlyName = "Ultrawide 34\"", HardwareId = "DISP003", IsActive = true, IsPrimary = true, Width = 3440, Height = 1440, RefreshRateNumerator = 200, RefreshRateDenominator = 1, PositionX = 0, PositionY = 0, DpiPercent = 100, SupportedRefreshRates = [200, 144, 120, 60], MaxRefreshRateHz = 200, SupportedResolutions = ["3440x1440", "2560x1440"], SupportsHdr = true, HdrEnabled = true },
                    new MonitorConfig { FriendlyName = "Main QHD 27\"", HardwareId = "DISP001", IsActive = true, IsPrimary = false, Width = 2560, Height = 1440, RefreshRateNumerator = 165, RefreshRateDenominator = 1, PositionX = 3440, PositionY = 0, DpiPercent = 100, SupportedRefreshRates = [165, 144, 120, 60], MaxRefreshRateHz = 165, SupportedResolutions = ["2560x1440", "1920x1080"], SupportsHdr = true },
                    new MonitorConfig { FriendlyName = "Secondary 24\"", HardwareId = "DISP002", IsActive = false, IsPrimary = false, Width = 1920, Height = 1080, RefreshRateNumerator = 60, RefreshRateDenominator = 1, PositionX = -1920, PositionY = 0, DpiPercent = 100, SupportedRefreshRates = [60], MaxRefreshRateHz = 60, SupportedResolutions = ["1920x1080"] }
                ],
                Audio = new AudioProfileConfig
                {
                    OutputDeviceName = "Gaming Headset (USB)",
                    InputDeviceName = "Headset Microphone (USB)"
                }
            };

            var tripleProfile = new DisplayProfile
            {
                Name = "All Displays",
                Description = "All three monitors active simultaneously",
                IsDefault = false,
                Monitors =
                [
                    new MonitorConfig { FriendlyName = "Main QHD 27\"", HardwareId = "DISP001", IsActive = true, IsPrimary = true, Width = 2560, Height = 1440, RefreshRateNumerator = 165, RefreshRateDenominator = 1, PositionX = 0, PositionY = 0, DpiPercent = 100 },
                    new MonitorConfig { FriendlyName = "Secondary 24\"", HardwareId = "DISP002", IsActive = true, IsPrimary = false, Width = 1920, Height = 1080, RefreshRateNumerator = 60, RefreshRateDenominator = 1, PositionX = 2560, PositionY = 0, DpiPercent = 100 },
                    new MonitorConfig { FriendlyName = "Ultrawide 34\"", HardwareId = "DISP003", IsActive = true, IsPrimary = false, Width = 3440, Height = 1440, RefreshRateNumerator = 200, RefreshRateDenominator = 1, PositionX = 4480, PositionY = 0, DpiPercent = 100 }
                ]
            };

            var demoCfg = new AppConfig
            {
                Profiles = [desktopProfile, rigProfile, tripleProfile],
                LastActiveProfileId = desktopProfile.Id,
                DefaultDesktopFolderPath = @"C:\Users\You\Desktop"
            };

            var orch = new ProfileOrchestrator(displayService, wallpaperService, audioService, desktopFolderService, iconPosService, cfgService, demoCfg);
            using var hk = new HotkeyService();
            using var tray = new TrayIconService();
            var auto = new AutostartService();

            void RenderWindowToPng(Window w, string fileName, double width, double height, Action? beforeRender = null)
            {
                w.Left = -10000;
                w.Top = -10000;
                w.Width = width;
                w.Height = height;
                w.ShowInTaskbar = false;
                w.Show();

                // Let WPF animations & bindings finish completely so Opacity is 1.0
                var frame = new System.Windows.Threading.DispatcherFrame();
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);

                beforeRender?.Invoke();
                w.UpdateLayout();

                // Pump briefly so selection-triggered fade-ins finish completely
                var frame2 = new System.Windows.Threading.DispatcherFrame();
                var timer2 = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                timer2.Tick += (_, _) => { timer2.Stop(); frame2.Continue = false; };
                timer2.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame2);

                w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                w.UpdateLayout();

                var root = w.Content as FrameworkElement ?? w;
                root.BeginAnimation(UIElement.OpacityProperty, null);
                root.Opacity = 1.0;

                int pxW = Math.Max(1, (int)Math.Round(w.ActualWidth > 0 ? w.ActualWidth : width));
                int pxH = Math.Max(1, (int)Math.Round(w.ActualHeight > 0 ? w.ActualHeight : height));

                var dv = new System.Windows.Media.DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    var bg = w.Background ?? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0E, 0x0E, 0x10));
                    dc.DrawRectangle(bg, null, new Rect(0, 0, pxW, pxH));
                    dc.DrawRectangle(new System.Windows.Media.VisualBrush(root) { Stretch = System.Windows.Media.Stretch.None, AlignmentX = System.Windows.Media.AlignmentX.Left, AlignmentY = System.Windows.Media.AlignmentY.Top }, null, new Rect(0, 0, pxW, pxH));
                }

                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(pxW, pxH, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(dv);

                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var fs = File.Create(Path.Combine(outDir, fileName));
                enc.Save(fs);
                w.Hide();
            }

            var mainWin = new MainWindow(demoCfg, cfgService, displayService, audioService, desktopFolderService, orch, auto, hk, tray);
            RenderWindowToPng(mainWin, "main-window.png", mainWin.Width > 0 ? mainWin.Width : 980, mainWin.Height > 0 ? mainWin.Height : 650, () =>
            {
                if (mainWin.FindName("ProfileListBox") is System.Windows.Controls.ListBox lb && lb.Items.Count > 1)
                    lb.SelectedIndex = 1; // Select Gaming / Rig for rich preview
            });
            mainWin.AllowExit();
            mainWin.Close();

            var editWin = new EditProfileWindow(rigProfile, isCurrentlyActive: true, demoCfg, displayService, audioService, desktopFolderService);
            RenderWindowToPng(editWin, "edit-profile.png", editWin.Width > 0 ? editWin.Width : 860, editWin.Height > 0 ? editWin.Height : 760);
            editWin.Close();

            var settingsWin = new SettingsWindow(demoCfg, cfgService, auto);
            RenderWindowToPng(settingsWin, "settings.png", settingsWin.Width > 0 ? settingsWin.Width : 540, settingsWin.Height > 0 ? settingsWin.Height : 540, () =>
            {
                if (settingsWin.FindName("ConfigPathTextBlock") is System.Windows.Controls.TextBlock tb)
                    tb.Text = @"C:\Users\You\AppData\Local\DisplayFlow\config.json";
            });
            settingsWin.Close();

            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(outDir, "screenshot_error.txt"), ex.ToString());
            return 1;
        }
    }
}
