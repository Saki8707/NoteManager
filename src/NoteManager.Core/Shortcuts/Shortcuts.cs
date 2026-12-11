namespace NoteManager.Core.Shortcuts;

[Flags]
public enum KeyMods { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Win = 8 }

/// <summary>Kombinacija tastera, npr. "Ctrl+Shift+1". Key je naziv tastera (A-Z, 0-9, F1-F24, Tab, ...).</summary>
public readonly record struct KeyChord(KeyMods Mods, string Key)
{
    public bool IsEmpty => string.IsNullOrEmpty(Key);

    public override string ToString()
    {
        if (IsEmpty) return "";
        var parts = new List<string>();
        if (Mods.HasFlag(KeyMods.Ctrl)) parts.Add("Ctrl");
        if (Mods.HasFlag(KeyMods.Shift)) parts.Add("Shift");
        if (Mods.HasFlag(KeyMods.Alt)) parts.Add("Alt");
        if (Mods.HasFlag(KeyMods.Win)) parts.Add("Win");
        parts.Add(Key);
        return string.Join("+", parts);
    }

    public static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        KeyMods mods = KeyMods.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= KeyMods.Ctrl; break;
                case "shift": mods |= KeyMods.Shift; break;
                case "alt": mods |= KeyMods.Alt; break;
                case "win": case "windows": mods |= KeyMods.Win; break;
                default: return false;
            }
        }
        var key = NormalizeKey(parts[^1]);
        if (key == null) return false;
        chord = new KeyChord(mods, key);
        return true;
    }

    public static string? NormalizeKey(string k)
    {
        if (string.IsNullOrWhiteSpace(k)) return null;
        k = k.Trim();
        if (k.Length == 1 && char.IsLetterOrDigit(k[0])) return k.ToUpperInvariant();
        if ((k.StartsWith('F') || k.StartsWith('f')) && int.TryParse(k[1..], out var f) && f is >= 1 and <= 24) return "F" + f;
        var named = new[] { "Tab", "Enter", "Escape", "Space", "Delete", "Insert", "Home", "End", "PageUp", "PageDown",
                            "Left", "Right", "Up", "Down", "Back", "Oem1", "OemPlus", "OemComma", "OemMinus", "OemPeriod" };
        var m = named.FirstOrDefault(n => string.Equals(n, k, StringComparison.OrdinalIgnoreCase));
        return m;
    }
}

public static class ShortcutActions
{
    public const string CopyCrm = "CopyCrm", CopyKayako = "CopyKayako", CopyExcel = "CopyExcel",
        Clear = "Clear", UndoClear = "UndoClear", NewTab = "NewTab", CloseTab = "CloseTab",
        NextTab = "NextTab", PrevTab = "PrevTab", ReopenTab = "ReopenTab", Recognize = "Recognize",
        History = "History", Templates = "Templates", ShowApp = "ShowApp", ToggleCompact = "ToggleCompact",
        Statistics = "Statistics", Settings = "Settings";

    public static readonly (string Id, string Label)[] All =
    {
        (CopyCrm, "Copy CRM"), (CopyKayako, "Copy Kayako"), (CopyExcel, "Copy Excel"),
        (Clear, "Clear"), (UndoClear, "Undo Clear"), (NewTab, "Novi tab"), (CloseTab, "Zatvori tab"),
        (NextTab, "Sledeći tab"), (PrevTab, "Prethodni tab"), (ReopenTab, "Vrati zatvoreni tab"),
        (Recognize, "Prepoznavanje"), (History, "Istorija"), (Templates, "Šabloni"),
        (Statistics, "Statistika"), (Settings, "Podešavanja"),
        (ShowApp, "Prikaz aplikacije"), (ToggleCompact, "Kompaktni režim"),
    };

    public static readonly IReadOnlyDictionary<string, string> DefaultLocal = new Dictionary<string, string>
    {
        [CopyCrm] = "Ctrl+Shift+1",
        [CopyKayako] = "Ctrl+Shift+2",
        [CopyExcel] = "Ctrl+Shift+3",
        [Clear] = "Ctrl+Shift+X",
        [UndoClear] = "Ctrl+Shift+Z",
        [NewTab] = "Ctrl+T",
        [CloseTab] = "Ctrl+W",
        [NextTab] = "Ctrl+Tab",
        [PrevTab] = "Ctrl+Shift+Tab",
        [ReopenTab] = "Ctrl+Shift+T",
        [Recognize] = "Ctrl+Shift+R",
        [History] = "Ctrl+H",
        [Templates] = "",
        [Statistics] = "",
        [Settings] = "",
        [ShowApp] = "",
        [ToggleCompact] = "",
    };

    public static string Label(string id) => All.FirstOrDefault(a => a.Id == id).Label ?? id;
}

public static class ShortcutConflicts
{
    /// <summary>Prečice koje Windows ili standardno uređivanje teksta već koriste.</summary>
    public static readonly IReadOnlyDictionary<string, string> Reserved = new Dictionary<string, string>
    {
        ["Alt+F4"] = "Windows: zatvaranje prozora",
        ["Alt+Tab"] = "Windows: prebacivanje prozora",
        ["Alt+Shift+Tab"] = "Windows: prebacivanje prozora",
        ["Alt+Escape"] = "Windows: prebacivanje prozora",
        ["Alt+Space"] = "Windows: meni prozora",
        ["Ctrl+Escape"] = "Windows: Start meni",
        ["Ctrl+Shift+Escape"] = "Windows: Task Manager",
        ["Ctrl+Alt+Delete"] = "Windows: bezbednosni ekran",
        ["Ctrl+C"] = "Uređivanje: kopiraj",
        ["Ctrl+V"] = "Uređivanje: nalepi",
        ["Ctrl+X"] = "Uređivanje: iseci",
        ["Ctrl+A"] = "Uređivanje: označi sve",
        ["Ctrl+Z"] = "Uređivanje: poništi",
        ["Ctrl+Y"] = "Uređivanje: ponovi",
        ["Ctrl+Insert"] = "Uređivanje: kopiraj",
        ["Shift+Insert"] = "Uređivanje: nalepi",
        ["Shift+Delete"] = "Uređivanje: iseci",
        ["Ctrl+Left"] = "Uređivanje: reč levo",
        ["Ctrl+Right"] = "Uređivanje: reč desno",
        ["Ctrl+Back"] = "Uređivanje: obriši reč",
        ["Ctrl+Delete"] = "Uređivanje: obriši reč",
    };

    /// <summary>Vraća opis konflikta ili null. Sve kombinacije sa Win tasterom pripadaju Windowsu.</summary>
    public static string? CheckReserved(KeyChord c, bool global)
    {
        if (c.IsEmpty) return null;
        if (c.Mods.HasFlag(KeyMods.Win)) return "Kombinacije sa Windows tasterom su rezervisane za sistem.";
        if (Reserved.TryGetValue(c.ToString(), out var why)) return why;
        if (c.Mods == KeyMods.None && !c.Key.StartsWith('F')) return "Taster bez Ctrl/Alt ometa kucanje teksta.";
        if (c.Mods == KeyMods.Shift && c.Key.Length == 1) return "Shift + slovo/cifra ometa kucanje teksta.";
        if (global && c.Mods == KeyMods.Shift) return "Globalna prečica mora imati Ctrl ili Alt.";
        return null;
    }

    /// <summary>Konflikti unutar aplikacije: ista kombinacija dodeljena različitim akcijama.</summary>
    public static IReadOnlyList<(string Chord, List<string> Actions)> FindDuplicates(IReadOnlyDictionary<string, string> map)
    {
        return map.Where(kv => KeyChord.TryParse(kv.Value, out _))
            .GroupBy(kv => { KeyChord.TryParse(kv.Value, out var c); return c.ToString(); })
            .Where(g => g.Count() > 1)
            .Select(g => (g.Key, g.Select(x => x.Key).ToList()))
            .ToList();
    }
}
