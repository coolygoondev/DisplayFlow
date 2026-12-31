using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace DisplayFlow.Services;

public class DesktopIconEntry
{
    public string Name { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
}

public class DesktopIconPositionService
{
    private const uint PROCESS_VM_OPERATION = 0x0008;
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_VM_WRITE = 0x0020;

    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RELEASE = 0x8000;
    private const uint PAGE_READWRITE = 0x04;

    private const uint LVM_GETITEMCOUNT = 0x1004;
    private const uint LVM_GETITEMPOSITION = 0x1010;
    private const uint LVM_SETITEMPOSITION32 = 0x1031;
    private const uint LVM_GETITEMTEXTW = 0x1073;
    private const uint LVIF_TEXT = 0x0001;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _storageDir;

    public DesktopIconPositionService(string? configDirectory = null)
    {
        _storageDir = Path.Combine(
            configDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DisplayFlow"),
            "icon_layouts");
    }

    public string GetLayoutFilePath(string profileId) =>
        Path.Combine(_storageDir, $"{profileId}.json");

    public bool HasSavedLayout(string profileId) =>
        File.Exists(GetLayoutFilePath(profileId));

    public int SavePositions(string profileId)
    {
        var entries = CaptureCurrentPositions();
        if (entries.Count == 0)
            return 0;

        Directory.CreateDirectory(_storageDir);
        var path = GetLayoutFilePath(profileId);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(entries, JsonOptions));
        File.Move(tmp, path, overwrite: true);
        return entries.Count;
    }

    public async Task<int> RestorePositionsAsync(string profileId, int waitForShellMs = 4000)
    {
        var path = GetLayoutFilePath(profileId);
        if (!File.Exists(path))
            return 0;

        List<DesktopIconEntry>? saved;
        try
        {
            saved = JsonSerializer.Deserialize<List<DesktopIconEntry>>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return 0;
        }

        if (saved == null || saved.Count == 0)
            return 0;

        // Group duplicates into queues so two icons with the same name never collide on the same cell
        var map = saved
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        IntPtr listView = IntPtr.Zero;
        int elapsed = 0;
        while (elapsed < waitForShellMs)
        {
            listView = FindDesktopListView();
            if (listView != IntPtr.Zero && SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32() > 0)
                break;

            await Task.Delay(200).ConfigureAwait(false);
            elapsed += 200;
        }

        if (listView == IntPtr.Zero)
            return 0;

        // First pass after Explorer/display transition
        int restored = ApplyPositionsToListView(listView, map);

        // Second pass after Explorer finishes its own icon reflow/snap
        await Task.Delay(650).ConfigureAwait(false);
        IntPtr listView2 = FindDesktopListView();
        if (listView2 != IntPtr.Zero)
            restored = ApplyPositionsToListView(listView2, map);

        return restored;
    }

    public async Task<bool> PlaceSingleIconAsync(string iconName, int screenX, int screenY, int waitMs = 3000)
    {
        if (string.IsNullOrWhiteSpace(iconName)) return false;

        var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        int targetX = Math.Max(0, (screenX - vs.Left) - 38);
        int targetY = Math.Max(0, (screenY - vs.Top) - 42);

        var singleMap = new Dictionary<string, List<DesktopIconEntry>>(StringComparer.OrdinalIgnoreCase)
        {
            [iconName] = [new DesktopIconEntry { Name = iconName, X = targetX, Y = targetY }]
        };

        int elapsed = 0;
        while (elapsed < waitMs)
        {
            IntPtr lv = FindDesktopListView();
            if (lv != IntPtr.Zero)
            {
                int placed = ApplyPositionsToListView(lv, singleMap);
                if (placed > 0)
                {
                    await Task.Delay(350).ConfigureAwait(false);
                    IntPtr lv2 = FindDesktopListView();
                    if (lv2 != IntPtr.Zero)
                        ApplyPositionsToListView(lv2, singleMap);
                    return true;
                }
            }
            await Task.Delay(200).ConfigureAwait(false);
            elapsed += 200;
        }
        return false;
    }

    public static bool IsDesktopListViewAvailable() => FindDesktopListView() != IntPtr.Zero;

    public List<DesktopIconEntry> CaptureCurrentPositions()
    {
        var results = new List<DesktopIconEntry>();
        IntPtr listView = FindDesktopListView();
        if (listView == IntPtr.Zero)
            return results;

        GetWindowThreadProcessId(listView, out uint pid);
        if (pid == 0)
            return results;

        int count = SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
        if (count <= 0)
            return results;

        IntPtr hProcess = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, pid);
        if (hProcess == IntPtr.Zero)
            return results;

        const int textChars = 260;
        int textBytes = textChars * 2;
        int lvItemSize = Marshal.SizeOf<LVITEMW>();
        int pointSize = Marshal.SizeOf<POINT>();

        IntPtr remoteMem = VirtualAllocEx(hProcess, IntPtr.Zero, (nuint)(lvItemSize + textBytes + pointSize), MEM_COMMIT, PAGE_READWRITE);
        if (remoteMem == IntPtr.Zero)
        {
            CloseHandle(hProcess);
            return results;
        }

        IntPtr remoteItem = remoteMem;
        IntPtr remoteText = remoteMem + lvItemSize;
        IntPtr remotePoint = remoteText + textBytes;

        byte[] textBuf = new byte[textBytes];
        byte[] pointBuf = new byte[pointSize];

        try
        {
            for (int i = 0; i < count; i++)
            {
                var item = new LVITEMW
                {
                    mask = LVIF_TEXT,
                    iItem = i,
                    iSubItem = 0,
                    pszText = remoteText,
                    cchTextMax = textChars
                };

                byte[] itemBytes = StructToBytes(item);
                if (!WriteProcessMemory(hProcess, remoteItem, itemBytes, (nuint)itemBytes.Length, out _))
                    continue;

                int charsRead = SendMessage(listView, LVM_GETITEMTEXTW, i, remoteItem).ToInt32();
                if (charsRead <= 0)
                    continue;

                if (!ReadProcessMemory(hProcess, remoteText, textBuf, (nuint)textBytes, out _))
                    continue;

                string name = System.Text.Encoding.Unicode.GetString(textBuf, 0, Math.Min(charsRead * 2, textBytes));

                if (SendMessage(listView, LVM_GETITEMPOSITION, i, remotePoint) == IntPtr.Zero)
                    continue;

                if (!ReadProcessMemory(hProcess, remotePoint, pointBuf, (nuint)pointSize, out _))
                    continue;

                var pt = BytesToStruct<POINT>(pointBuf);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    results.Add(new DesktopIconEntry { Name = name, X = pt.X, Y = pt.Y });
                }
            }
        }
        finally
        {
            VirtualFreeEx(hProcess, remoteMem, 0, MEM_RELEASE);
            CloseHandle(hProcess);
        }

        return results;
    }

    private static int ApplyPositionsToListView(IntPtr listView, Dictionary<string, List<DesktopIconEntry>> targetPositions)
    {
        GetWindowThreadProcessId(listView, out uint pid);
        if (pid == 0)
            return 0;

        int count = SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
        if (count <= 0)
            return 0;

        IntPtr hProcess = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, pid);
        if (hProcess == IntPtr.Zero)
            return 0;

        const int textChars = 260;
        int textBytes = textChars * 2;
        int lvItemSize = Marshal.SizeOf<LVITEMW>();
        int pointSize = Marshal.SizeOf<POINT>();

        IntPtr remoteMem = VirtualAllocEx(hProcess, IntPtr.Zero, (nuint)(lvItemSize + textBytes + pointSize), MEM_COMMIT, PAGE_READWRITE);
        if (remoteMem == IntPtr.Zero)
        {
            CloseHandle(hProcess);
            return 0;
        }

        IntPtr remoteItem = remoteMem;
        IntPtr remoteText = remoteMem + lvItemSize;
        IntPtr remotePoint = remoteText + textBytes;
        byte[] textBuf = new byte[textBytes];
        var usedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int restored = 0;

        try
        {
            for (int i = 0; i < count; i++)
            {
                var item = new LVITEMW
                {
                    mask = LVIF_TEXT,
                    iItem = i,
                    iSubItem = 0,
                    pszText = remoteText,
                    cchTextMax = textChars
                };

                byte[] itemBytes = StructToBytes(item);
                if (!WriteProcessMemory(hProcess, remoteItem, itemBytes, (nuint)itemBytes.Length, out _))
                    continue;

                int charsRead = SendMessage(listView, LVM_GETITEMTEXTW, i, remoteItem).ToInt32();
                if (charsRead <= 0)
                    continue;

                if (!ReadProcessMemory(hProcess, remoteText, textBuf, (nuint)textBytes, out _))
                    continue;

                string name = System.Text.Encoding.Unicode.GetString(textBuf, 0, Math.Min(charsRead * 2, textBytes));
                if (!targetPositions.TryGetValue(name, out var entries) || entries.Count == 0)
                    continue;

                usedCounts.TryGetValue(name, out int idx);
                if (idx >= entries.Count)
                    continue; // Leave unmapped extra duplicate untouched rather than colliding

                var entry = entries[idx];
                usedCounts[name] = idx + 1;

                var pt = new POINT { X = entry.X, Y = entry.Y };
                byte[] ptBytes = StructToBytes(pt);
                if (WriteProcessMemory(hProcess, remotePoint, ptBytes, (nuint)ptBytes.Length, out _))
                {
                    SendMessage(listView, LVM_SETITEMPOSITION32, i, remotePoint);
                    restored++;
                }
            }
        }
        finally
        {
            VirtualFreeEx(hProcess, remoteMem, 0, MEM_RELEASE);
            CloseHandle(hProcess);
        }

        return restored;
    }

    private static IntPtr FindDesktopListView()
    {
        IntPtr progman = FindWindow("Progman", null);
        IntPtr defView = progman != IntPtr.Zero
            ? FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null)
            : IntPtr.Zero;

        if (defView == IntPtr.Zero)
        {
            EnumWindows((hWnd, _) =>
            {
                IntPtr child = FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (child != IntPtr.Zero)
                {
                    defView = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
        }

        return defView != IntPtr.Zero
            ? FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView")
            : IntPtr.Zero;
    }

    private static byte[] StructToBytes<T>(T value) where T : struct
    {
        int size = Marshal.SizeOf<T>();
        byte[] bytes = new byte[size];
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(value, ptr, false);
            Marshal.Copy(ptr, bytes, 0, size);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return bytes;
    }

    private static T BytesToStruct<T>(byte[] bytes) where T : struct
    {
        int size = Marshal.SizeOf<T>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.Copy(bytes, 0, ptr, size);
            return Marshal.PtrToStructure<T>(ptr);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LVITEMW
    {
        public uint mask;
        public int iItem;
        public int iSubItem;
        public uint state;
        public uint stateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
        public int iIndent;
        public int iGroupId;
        public uint cColumns;
        public IntPtr puColumns;
        public IntPtr piColFmt;
        public int iGroup;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, int wParam, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, nuint dwSize, uint flAllocationType, uint flProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, nuint dwSize, uint dwFreeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, nuint nSize, out nuint lpNumberOfBytesWritten);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, [Out] byte[] lpBuffer, nuint nSize, out nuint lpNumberOfBytesRead);
}
