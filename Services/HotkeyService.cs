using System.Windows.Interop;
using DisplayFlow.Models;
using DisplayFlow.Native;

namespace DisplayFlow.Services;

public class HotkeyService : IDisposable
{
    private const int BaseHotkeyId = 0x4100;
    private HwndSource? _hwndSource;
    private readonly Dictionary<int, string> _registeredProfileIds = new();
    private bool _disposed;

    public event Action<string>? HotkeyTriggered;

    public void Initialize()
    {
        if (_hwndSource != null)
            return;

        var parameters = new HwndSourceParameters("DisplayFlowHotkeyWindow")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE (message-only window)
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public List<string> RegisterProfiles(IEnumerable<DisplayProfile> profiles)
    {
        Initialize();
        UnregisterAll();

        var conflicts = new List<string>();
        int nextId = BaseHotkeyId;

        foreach (var profile in profiles)
        {
            if (profile.Hotkey.IsEmpty)
                continue;

            int id = nextId++;
            bool ok = HotkeyInterop.RegisterHotKey(
                _hwndSource!.Handle,
                id,
                profile.Hotkey.Modifiers,
                profile.Hotkey.VirtualKey);

            if (ok)
            {
                _registeredProfileIds[id] = profile.Id;
            }
            else
            {
                conflicts.Add($"{profile.Name} ({profile.Hotkey.ToDisplayString()})");
            }
        }

        return conflicts;
    }

    public void UnregisterAll()
    {
        if (_hwndSource == null)
            return;

        foreach (var id in _registeredProfileIds.Keys)
        {
            HotkeyInterop.UnregisterHotKey(_hwndSource.Handle, id);
        }
        _registeredProfileIds.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == HotkeyInterop.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (_registeredProfileIds.TryGetValue(id, out var profileId))
            {
                handled = true;
                HotkeyTriggered?.Invoke(profileId);
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource?.Dispose();
        _hwndSource = null;
    }
}
