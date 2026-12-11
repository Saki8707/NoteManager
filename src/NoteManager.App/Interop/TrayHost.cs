using System.Runtime.InteropServices;
using Microsoft.Win32;
using NoteManager.Core.Shortcuts;

namespace NoteManager.App.Interop;

/// <summary>
/// Skriveni Win32 prozor za poruke: ikonica u system tray-u (pored sata) i globalne prečice.
/// </summary>
internal sealed class TrayHost : IDisposable
{
    private const uint TrayMsg = Native.WM_USER + 77;
    public const int CmdShow = 1, CmdNew = 2, CmdHistory = 3, CmdSettings = 4, CmdExit = 5;

    private readonly Native.WndProc _proc; // drži referencu da je GC ne pokupi
    private readonly IntPtr _hwnd;
    private IntPtr _icon;
    private bool _iconAdded;
    private readonly Dictionary<int, string> _hotkeys = new();
    private readonly Action<Action> _post;

    public event Action<int>? MenuCommand;
    public event Action? DoubleClicked;
    public event Action<string>? HotkeyPressed;

    public TrayHost(string iconPath, Action<Action> postToUi)
    {
        _post = postToUi;
        _proc = WndProc;
        var wc = new Native.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = Native.GetModuleHandle(null),
            lpszClassName = "NoteManager.TrayHost." + Environment.ProcessId,
        };
        Native.RegisterClassEx(ref wc);
        _hwnd = Native.CreateWindowEx(0, wc.lpszClassName, "NoteManager Tray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        _icon = Native.LoadImage(IntPtr.Zero, iconPath, Native.IMAGE_ICON, 16, 16, Native.LR_LOADFROMFILE);
        AddIcon();
    }

    public IntPtr Handle => _hwnd;

    private void AddIcon()
    {
        var d = NewData();
        d.uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP;
        _iconAdded = Native.Shell_NotifyIcon(Native.NIM_ADD, ref d);
        d.uVersion = 4;
        Native.Shell_NotifyIcon(Native.NIM_SETVERSION, ref d);
    }

    private Native.NOTIFYICONDATA NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        uCallbackMessage = TrayMsg,
        hIcon = _icon,
        szTip = "Note Manager",
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == TrayMsg)
        {
            int ev = (int)((long)lParam & 0xFFFF);
            if (ev == Native.WM_LBUTTONDBLCLK) _post(() => DoubleClicked?.Invoke());
            else if (ev == Native.WM_CONTEXTMENU || ev == Native.WM_RBUTTONUP) ShowMenu();
            else if (ev == Native.NIN_SELECT || ev == Native.NIN_KEYSELECT) { /* jedan klik: ništa */ }
            return IntPtr.Zero;
        }
        if (msg == Native.WM_HOTKEY)
        {
            if (_hotkeys.TryGetValue((int)wParam, out var action)) _post(() => HotkeyPressed?.Invoke(action));
            return IntPtr.Zero;
        }
        // Explorer je restartovan → ponovo dodaj ikonicu
        if (msg == TaskbarCreated) { AddIcon(); return IntPtr.Zero; }
        return Native.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string s);

    private void ShowMenu()
    {
        var m = Native.CreatePopupMenu();
        Native.AppendMenu(m, Native.MF_STRING, (UIntPtr)CmdShow, "Prikaži aplikaciju");
        Native.AppendMenu(m, Native.MF_STRING, (UIntPtr)CmdNew, "Novi unos");
        Native.AppendMenu(m, Native.MF_STRING, (UIntPtr)CmdHistory, "Istorija");
        Native.AppendMenu(m, Native.MF_STRING, (UIntPtr)CmdSettings, "Podešavanja");
        Native.AppendMenu(m, Native.MF_SEPARATOR, UIntPtr.Zero, null);
        Native.AppendMenu(m, Native.MF_STRING, (UIntPtr)CmdExit, "Izlaz");
        Native.GetCursorPos(out var pt);
        Native.SetForegroundWindow(_hwnd);
        var cmd = Native.TrackPopupMenuEx(m, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON | Native.TPM_BOTTOMALIGN, pt.X, pt.Y, _hwnd, IntPtr.Zero);
        Native.PostMessage(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);
        Native.DestroyMenu(m);
        if (cmd != 0) _post(() => MenuCommand?.Invoke((int)cmd));
    }

    /// <summary>Registruje globalne prečice. Vraća akcije čija prečica je već zauzeta (Windows ili druga aplikacija).</summary>
    public List<(string Action, string Chord)> SetHotkeys(IReadOnlyDictionary<string, string> map)
    {
        foreach (var id in _hotkeys.Keys) Native.UnregisterHotKey(_hwnd, id);
        _hotkeys.Clear();
        var failed = new List<(string, string)>();
        int next = 1;
        foreach (var (action, text) in map)
        {
            if (!KeyChord.TryParse(text, out var chord) || chord.IsEmpty) continue;
            var vk = KeyNames.ToVirtualKey(chord.Key);
            if (vk == 0) { failed.Add((action, text)); continue; }
            uint mods = Native.MOD_NOREPEAT;
            if (chord.Mods.HasFlag(KeyMods.Ctrl)) mods |= Native.MOD_CONTROL;
            if (chord.Mods.HasFlag(KeyMods.Shift)) mods |= Native.MOD_SHIFT;
            if (chord.Mods.HasFlag(KeyMods.Alt)) mods |= Native.MOD_ALT;
            if (chord.Mods.HasFlag(KeyMods.Win)) mods |= Native.MOD_WIN;
            int id = next++;
            if (Native.RegisterHotKey(_hwnd, id, mods, vk)) _hotkeys[id] = action;
            else failed.Add((action, chord.ToString()));
        }
        return failed;
    }

    /// <summary>Proverava da li je kombinacija slobodna za globalnu upotrebu (privremenom registracijom).</summary>
    public bool IsGloballyAvailable(KeyChord chord)
    {
        var vk = KeyNames.ToVirtualKey(chord.Key);
        if (vk == 0) return false;
        if (_hotkeys.Count > 0)
        {
            // ako je već registrovana od strane nas, smatra se slobodnom
        }
        uint mods = Native.MOD_NOREPEAT;
        if (chord.Mods.HasFlag(KeyMods.Ctrl)) mods |= Native.MOD_CONTROL;
        if (chord.Mods.HasFlag(KeyMods.Shift)) mods |= Native.MOD_SHIFT;
        if (chord.Mods.HasFlag(KeyMods.Alt)) mods |= Native.MOD_ALT;
        if (chord.Mods.HasFlag(KeyMods.Win)) mods |= Native.MOD_WIN;
        const int probeId = 0xBFFF;
        if (!Native.RegisterHotKey(_hwnd, probeId, mods, vk)) return false;
        Native.UnregisterHotKey(_hwnd, probeId);
        return true;
    }

    public void Dispose()
    {
        foreach (var id in _hotkeys.Keys) Native.UnregisterHotKey(_hwnd, id);
        _hotkeys.Clear();
        if (_iconAdded)
        {
            var d = NewData();
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref d);
            _iconAdded = false;
        }
        if (_icon != IntPtr.Zero) { Native.DestroyIcon(_icon); _icon = IntPtr.Zero; }
        Native.DestroyWindow(_hwnd);
    }
}

internal static class KeyNames
{
    public static uint ToVirtualKey(string key)
    {
        if (key.Length == 1)
        {
            char c = char.ToUpperInvariant(key[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return c;
        }
        if (key.StartsWith('F') && int.TryParse(key[1..], out var f) && f is >= 1 and <= 24) return (uint)(0x70 + f - 1);
        return key switch
        {
            "Tab" => 0x09, "Enter" => 0x0D, "Escape" => 0x1B, "Space" => 0x20, "Back" => 0x08,
            "Delete" => 0x2E, "Insert" => 0x2D, "Home" => 0x24, "End" => 0x23, "PageUp" => 0x21, "PageDown" => 0x22,
            "Left" => 0x25, "Up" => 0x26, "Right" => 0x27, "Down" => 0x28,
            "Oem1" => 0xBA, "OemPlus" => 0xBB, "OemComma" => 0xBC, "OemMinus" => 0xBD, "OemPeriod" => 0xBE,
            _ => 0
        };
    }

    /// <summary>Naziv tastera iz Windows virtuelnog koda (za snimanje prečice).</summary>
    public static string? FromVirtualKey(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A or >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return ((char)('0' + vk - 0x60)).ToString(); // numerička tastatura
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x70 + 1);
        return vk switch
        {
            0x09 => "Tab", 0x0D => "Enter", 0x1B => "Escape", 0x20 => "Space", 0x08 => "Back",
            0x2E => "Delete", 0x2D => "Insert", 0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
            0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
            0xBA => "Oem1", 0xBB => "OemPlus", 0xBC => "OemComma", 0xBD => "OemMinus", 0xBE => "OemPeriod",
            _ => null
        };
    }
}

internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "NoteManager";

    /// <summary>Upis u HKCU (bez administratorskih prava).</summary>
    public static void Apply(bool enabled, bool minimized)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (enabled)
        {
            var exe = Environment.ProcessPath ?? "";
            key.SetValue(ValueName, $"\"{exe}\"" + (minimized ? " --minimized" : ""));
        }
        else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
    }

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
        return key?.GetValue(ValueName) != null;
    }
}
