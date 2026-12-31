using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DisplayFlow.Models;
using DisplayFlow.Native;

namespace DisplayFlow.Services;

public class DesktopFolderService
{
    public string GetCurrentDesktopFolder()
    {
        IntPtr pathPtr = IntPtr.Zero;
        try
        {
            int hr = ShellFolderInterop.SHGetKnownFolderPath(
                ShellFolderInterop.FOLDERID_Desktop, 0, IntPtr.Zero, out pathPtr);
            if (hr == 0 && pathPtr != IntPtr.Zero)
            {
                return Marshal.PtrToStringUni(pathPtr) ?? string.Empty;
            }
        }
        finally
        {
            if (pathPtr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(pathPtr);
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    public string EnsureDefaultDesktopFolder(AppConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.DefaultDesktopFolderPath) &&
            Directory.Exists(config.DefaultDesktopFolderPath))
        {
            return config.DefaultDesktopFolderPath;
        }

        var current = GetCurrentDesktopFolder();
        if (string.IsNullOrWhiteSpace(current))
        {
            current = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Desktop");
        }

        config.DefaultDesktopFolderPath = current;
        return current;
    }

    public string CreateProfileDesktopFolder(string profileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(profileName
            .Select(ch => invalid.Contains(ch) ? '_' : ch)
            .ToArray())
            .Trim();

        if (string.IsNullOrWhiteSpace(clean))
            clean = "Profil";

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folderPath = Path.Combine(userProfile, $"Desktop_{clean}");
        Directory.CreateDirectory(folderPath);
        return folderPath;
    }

    /// <summary>
    /// Switches the Windows Desktop known folder to targetFolder (or defaultFolder if empty).
    /// Returns (Switched, Success, Message).
    /// </summary>
    public async Task<(bool Switched, bool Success, string Message)> ApplyDesktopFolderAsync(
        string? targetFolder,
        string defaultFolder)
    {
        string effective = string.IsNullOrWhiteSpace(targetFolder) ? defaultFolder : targetFolder;
        if (string.IsNullOrWhiteSpace(effective))
            return (false, true, "Kein Zielordner angegeben.");

        string normalizedTarget;
        string normalizedCurrent;
        try
        {
            normalizedTarget = Path.GetFullPath(effective).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            normalizedCurrent = Path.GetFullPath(GetCurrentDesktopFolder()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex)
        {
            return (false, false, $"Ungültiger Desktop-Pfad: {ex.Message}");
        }

        if (string.Equals(normalizedTarget, normalizedCurrent, StringComparison.OrdinalIgnoreCase))
            return (false, true, "Desktop-Ordner bereits aktiv.");

        try
        {
            Directory.CreateDirectory(normalizedTarget);

            int hr = ShellFolderInterop.SHSetKnownFolderPath(
                ShellFolderInterop.FOLDERID_Desktop, 0, IntPtr.Zero, normalizedTarget);
            if (hr != 0)
                return (false, false, $"SHSetKnownFolderPath fehlgeschlagen (HRESULT 0x{hr:X8}).");

            ShellFolderInterop.SHChangeNotify(
                ShellFolderInterop.SHCNE_ASSOCCHANGED,
                ShellFolderInterop.SHCNF_IDLIST,
                IntPtr.Zero,
                IntPtr.Zero);

            // Restart Explorer so desktop icons reload immediately from the new folder
            await RestartExplorerAsync().ConfigureAwait(false);
            return (true, true, "Desktop-Ordner gewechselt.");
        }
        catch (Exception ex)
        {
            return (false, false, $"Desktop-Ordner-Wechsel fehlgeschlagen: {ex.Message}");
        }
    }

    private static async Task RestartExplorerAsync()
    {
        var explorers = Process.GetProcessesByName("explorer");
        foreach (var proc in explorers)
        {
            try
            {
                proc.Kill();
                proc.WaitForExit(3000);
            }
            catch
            {
                // Ignore race conditions if Explorer already exited
            }
            finally
            {
                proc.Dispose();
            }
        }

        await Task.Delay(350).ConfigureAwait(false);

        // Ensure Explorer is running again (Windows usually auto-restarts it)
        if (Process.GetProcessesByName("explorer").Length == 0)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = true
            });
        }

        // Wait until the desktop SysListView32 shell window is back up (up to ~4 s)
        int waited = 0;
        while (waited < 4000)
        {
            if (DesktopIconPositionService.IsDesktopListViewAvailable())
                break;
            await Task.Delay(200).ConfigureAwait(false);
            waited += 200;
        }
        await Task.Delay(350).ConfigureAwait(false);
    }
}
