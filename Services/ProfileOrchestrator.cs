using System.Diagnostics;
using System.Globalization;
using DisplayFlow.Models;
using DisplayFlow.Native;

namespace DisplayFlow.Services;

public class ProfileApplyResult
{
    public bool Success { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
    public TimeSpan Elapsed { get; init; }
}

public class ProfileOrchestrator
{
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly DisplayService _displayService;
    private readonly WallpaperService _wallpaperService;
    private readonly AudioService _audioService;
    private readonly DesktopFolderService _desktopFolderService;
    private readonly DesktopIconPositionService _iconPositionService;
    private readonly ConfigService _configService;
    private readonly AppConfig _config;

    public event Action<string>? ProfileApplied;
    public event Action<string>? StatusChanged;

    public ProfileOrchestrator(
        DisplayService displayService,
        WallpaperService wallpaperService,
        AudioService audioService,
        DesktopFolderService desktopFolderService,
        DesktopIconPositionService iconPositionService,
        ConfigService configService,
        AppConfig config)
    {
        _displayService = displayService;
        _wallpaperService = wallpaperService;
        _audioService = audioService;
        _desktopFolderService = desktopFolderService;
        _iconPositionService = iconPositionService;
        _configService = configService;
        _config = config;
    }

    public async Task<ProfileApplyResult> ApplyProfileAsync(DisplayProfile profile)
    {
        if (!await _applyLock.WaitAsync(0))
        {
            return new ProfileApplyResult
            {
                Success = false,
                StatusMessage = "Ein Profilwechsel läuft bereits…"
            };
        }

        try
        {
            var sw = Stopwatch.StartNew();
            StatusChanged?.Invoke($"Wende '{profile.Name}' an…");

            // 0. Save current Desktop icon positions to the profile we are leaving
            // Only overwrite if the current Windows Desktop folder matches that profile's expected folder
            var defaultDesktop = _desktopFolderService.EnsureDefaultDesktopFolder(_config);
            if (!string.IsNullOrWhiteSpace(_config.LastActiveProfileId))
            {
                try
                {
                    var prevProfile = _config.Profiles.FirstOrDefault(p =>
                        string.Equals(p.Id, _config.LastActiveProfileId, StringComparison.OrdinalIgnoreCase));
                    if (prevProfile != null)
                    {
                        var expectedFolder = string.IsNullOrWhiteSpace(prevProfile.DesktopFolderPath)
                            ? defaultDesktop
                            : prevProfile.DesktopFolderPath;
                        var actualFolder = _desktopFolderService.GetCurrentDesktopFolder();
                        if (string.Equals(
                            expectedFolder.TrimEnd('\\', '/'),
                            actualFolder.TrimEnd('\\', '/'),
                            StringComparison.OrdinalIgnoreCase))
                        {
                            _iconPositionService.SavePositions(prevProfile.Id);
                        }
                    }
                }
                catch
                {
                    // Best-effort backup
                }
            }

            // 1. Apply Display layout on background thread
            var displayResult = await Task.Run(() => _displayService.ApplyProfile(profile));
            if (!displayResult.Success)
            {
                StatusChanged?.Invoke(displayResult.Message);
                return new ProfileApplyResult
                {
                    Success = false,
                    StatusMessage = displayResult.Message,
                    Elapsed = sw.Elapsed
                };
            }

            // 2. Switch per-profile Desktop folder (only restarts Explorer when folder actually changes)
            var warnings = new List<string>();
            bool desktopSwitched = false;
            if (!string.IsNullOrWhiteSpace(profile.DesktopFolderPath) ||
                !string.Equals(
                    _desktopFolderService.GetCurrentDesktopFolder().TrimEnd('\\', '/'),
                    defaultDesktop.TrimEnd('\\', '/'),
                    StringComparison.OrdinalIgnoreCase))
            {
                var desktopResult = await _desktopFolderService.ApplyDesktopFolderAsync(
                    profile.DesktopFolderPath, defaultDesktop);
                desktopSwitched = desktopResult.Switched;
                if (!desktopResult.Success)
                    warnings.Add(desktopResult.Message);
            }

            // 3. Apply Wallpapers via IDesktopWallpaper (STA thread)
            var fit = Enum.IsDefined(typeof(DesktopWallpaperPosition), _config.WallpaperPosition)
                ? (DesktopWallpaperPosition)_config.WallpaperPosition
                : DesktopWallpaperPosition.Fill;
            int wallpapersApplied = await _wallpaperService.ApplyWallpapersAsync(profile, fit);

            // 3b. Restore saved Desktop icon positions for the target profile
            int iconsRestored = 0;
            try
            {
                iconsRestored = await _iconPositionService.RestorePositionsAsync(profile.Id);
            }
            catch
            {
                // Best-effort restore
            }

            // 4. Apply Audio output & input devices if configured (with smart USB re-enumeration matching + auto-update ID)
            bool audioUpdated = false;
            if (!string.IsNullOrWhiteSpace(profile.Audio.OutputDeviceId) || !string.IsNullOrWhiteSpace(profile.Audio.OutputDeviceName))
            {
                var (ok, matched) = await _audioService.SetDefaultDeviceWithInfoAsync(
                    profile.Audio.OutputDeviceId, profile.Audio.OutputDeviceName, capture: false);
                if (!ok)
                {
                    warnings.Add("Ausgabegerät nicht gefunden");
                }
                else if (matched != null && !string.Equals(profile.Audio.OutputDeviceId, matched.Id, StringComparison.OrdinalIgnoreCase))
                {
                    profile.Audio.OutputDeviceId = matched.Id;
                    profile.Audio.OutputDeviceName = matched.Name;
                    audioUpdated = true;
                }
            }

            if (!string.IsNullOrWhiteSpace(profile.Audio.InputDeviceId) || !string.IsNullOrWhiteSpace(profile.Audio.InputDeviceName))
            {
                var (ok, matched) = await _audioService.SetDefaultDeviceWithInfoAsync(
                    profile.Audio.InputDeviceId, profile.Audio.InputDeviceName, capture: true);
                if (!ok)
                {
                    warnings.Add("Mikrofon nicht gefunden");
                }
                else if (matched != null && !string.Equals(profile.Audio.InputDeviceId, matched.Id, StringComparison.OrdinalIgnoreCase))
                {
                    profile.Audio.InputDeviceId = matched.Id;
                    profile.Audio.InputDeviceName = matched.Name;
                    audioUpdated = true;
                }
            }

            sw.Stop();

            // 5. Persist LastActiveProfileId (and refreshed audio IDs if Windows re-enumerated USB mic/audio)
            _config.LastActiveProfileId = profile.Id;
            _configService.Save(_config);

            // 5b. Background audio re-assert after 1.5 s so Explorer restart / USB audio doesn't revert the mic
            if (!string.IsNullOrWhiteSpace(profile.Audio.InputDeviceId) || !string.IsNullOrWhiteSpace(profile.Audio.InputDeviceName))
            {
                var targetProfileId = profile.Id;
                var inId = profile.Audio.InputDeviceId;
                var inName = profile.Audio.InputDeviceName;
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1500).ConfigureAwait(false);
                    if (string.Equals(_config.LastActiveProfileId, targetProfileId, StringComparison.OrdinalIgnoreCase))
                        await _audioService.SetDefaultDeviceAsync(inId, inName, capture: true).ConfigureAwait(false);
                });
            }
            _ = audioUpdated;

            string seconds = sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.GetCultureInfo("de-DE"));
            string message = $"'{profile.Name}' angewendet in {seconds} s";
            if (warnings.Count > 0)
                message += $" ({string.Join(", ", warnings)})";
            else
            {
                var extras = new List<string>();
                if (desktopSwitched)
                    extras.Add("Desktop-Icons gewechselt");
                if (iconsRestored > 0)
                    extras.Add($"{iconsRestored} Icon-Pos. wiederhergestellt");
                if (wallpapersApplied > 0)
                    extras.Add($"{wallpapersApplied} Hintergrundbild{(wallpapersApplied == 1 ? "" : "er")}");
                if (extras.Count > 0)
                    message += $" • {string.Join(" • ", extras)}";
            }

            StatusChanged?.Invoke(message);
            ProfileApplied?.Invoke(profile.Id);

            return new ProfileApplyResult
            {
                Success = true,
                StatusMessage = message,
                Elapsed = sw.Elapsed
            };
        }
        catch (Exception ex)
        {
            string msg = $"Fehler beim Anwenden von '{profile.Name}': {ex.Message}";
            StatusChanged?.Invoke(msg);
            return new ProfileApplyResult
            {
                Success = false,
                StatusMessage = msg
            };
        }
        finally
        {
            _applyLock.Release();
        }
    }
}
