using System.IO;
using System.Runtime.InteropServices;
using DisplayFlow.Models;
using DisplayFlow.Native;

namespace DisplayFlow.Services;

public class WallpaperService
{
    public List<string> GetWallpaperMonitorPaths()
    {
        return RunOnSta(() =>
        {
            var result = new List<string>();
            var wallpaper = (IDesktopWallpaper)new DesktopWallpaperClass();
            try
            {
                uint count = wallpaper.GetMonitorDevicePathCount();
                for (uint i = 0; i < count; i++)
                {
                    var path = wallpaper.GetMonitorDevicePathAt(i);
                    if (!string.IsNullOrWhiteSpace(path))
                        result.Add(path);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(wallpaper);
            }
            return result;
        });
    }

    public Task<int> ApplyWallpapersAsync(DisplayProfile profile, DesktopWallpaperPosition fit)
    {
        var targets = profile.Monitors
            .Where(m => m.IsActive && !string.IsNullOrWhiteSpace(m.WallpaperPath) && File.Exists(m.WallpaperPath))
            .ToList();

        if (targets.Count == 0)
            return Task.FromResult(0);

        return Task.Run(() => RunOnSta(() =>
        {
            var wallpaper = (IDesktopWallpaper)new DesktopWallpaperClass();
            try
            {
                wallpaper.SetPosition(fit);

                // Normalize expected coordinates relative to primary for RECT fallback matching
                var primary = profile.Monitors.FirstOrDefault(m => m.IsActive && m.IsPrimary)
                              ?? profile.Monitors.FirstOrDefault(m => m.IsActive);
                int offX = primary?.PositionX ?? 0;
                int offY = primary?.PositionY ?? 0;

                // Poll Explorer/Shell until all active targets are visible (up to ~2.5 s)
                List<(string Path, NativeRect Rect)> shellMonitors = [];
                var matchedIds = new Dictionary<MonitorConfig, string>();

                for (int attempt = 0; attempt < 13; attempt++)
                {
                    shellMonitors = ReadShellMonitors(wallpaper);
                    matchedIds.Clear();

                    foreach (var target in targets)
                    {
                        var matched = MatchShellMonitor(target, shellMonitors, offX, offY);
                        if (matched != null)
                            matchedIds[target] = matched;
                    }

                    if (matchedIds.Count == targets.Count)
                        break;

                    Thread.Sleep(200);
                }

                int applied = 0;
                foreach (var (monitor, shellId) in matchedIds)
                {
                    try
                    {
                        var fullPath = Path.GetFullPath(monitor.WallpaperPath!);
                        wallpaper.SetWallpaper(shellId, fullPath);
                        applied++;
                    }
                    catch
                    {
                        // Continue with remaining monitors
                    }
                }

                return applied;
            }
            finally
            {
                Marshal.ReleaseComObject(wallpaper);
            }
        }));
    }

    private static List<(string Path, NativeRect Rect)> ReadShellMonitors(IDesktopWallpaper wallpaper)
    {
        var list = new List<(string, NativeRect)>();
        uint count = wallpaper.GetMonitorDevicePathCount();
        for (uint i = 0; i < count; i++)
        {
            try
            {
                var path = wallpaper.GetMonitorDevicePathAt(i);
                if (string.IsNullOrWhiteSpace(path))
                    continue;
                NativeRect rect = default;
                try
                {
                    rect = wallpaper.GetMonitorRECT(path);
                }
                catch
                {
                    // Inactive/unmapped shell monitor may throw
                }
                list.Add((path, rect));
            }
            catch
            {
                // Ignore transient shell enumeration errors
            }
        }
        return list;
    }

    private static string? MatchShellMonitor(
        MonitorConfig monitor,
        List<(string Path, NativeRect Rect)> shellMonitors,
        int offX,
        int offY)
    {
        // 1. Exact MonitorDevicePath match
        if (!string.IsNullOrWhiteSpace(monitor.MonitorDevicePath))
        {
            var exact = shellMonitors.FirstOrDefault(s =>
                string.Equals(s.Path, monitor.MonitorDevicePath, StringComparison.OrdinalIgnoreCase));
            if (exact.Path != null)
                return exact.Path;
        }

        // 2. HardwareId match (e.g. EDID vendor/product code from device path)
        var hwId = !string.IsNullOrWhiteSpace(monitor.HardwareId)
            ? monitor.HardwareId
            : MonitorConfig.ExtractHardwareId(monitor.MonitorDevicePath);

        if (!string.IsNullOrWhiteSpace(hwId))
        {
            var byHw = shellMonitors.FirstOrDefault(s =>
                string.Equals(MonitorConfig.ExtractHardwareId(s.Path), hwId, StringComparison.OrdinalIgnoreCase));
            if (byHw.Path != null)
                return byHw.Path;
        }

        // 3. Monitor RECT match against normalized coordinates
        int expectedX = monitor.PositionX - offX;
        int expectedY = monitor.PositionY - offY;
        var byRect = shellMonitors.FirstOrDefault(s =>
            s.Rect.Width > 0 && s.Rect.Height > 0 &&
            Math.Abs(s.Rect.Left - expectedX) <= 4 &&
            Math.Abs(s.Rect.Top - expectedY) <= 4 &&
            Math.Abs(s.Rect.Width - (int)monitor.Width) <= 4 &&
            Math.Abs(s.Rect.Height - (int)monitor.Height) <= 4);

        return byRect.Path;
    }

    private static T RunOnSta<T>(Func<T> action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return action();

        T result = default!;
        Exception? error = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error != null)
            throw error;

        return result;
    }
}
