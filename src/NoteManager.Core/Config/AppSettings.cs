using NoteManager.Core.Formatting;
using NoteManager.Core.Shortcuts;
using NoteManager.Core.Text;

namespace NoteManager.Core.Config;

public sealed class NoteTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
}

public enum AutoNewTabMode { Off, AfterAllThree, AfterSelected }

public sealed class GeneralSettings
{
    public bool CloseToTray { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public AutoNewTabMode AutoNewTab { get; set; } = AutoNewTabMode.Off;
    public bool AutoNewTabAfterCrm { get; set; } = false;
    public bool AutoNewTabAfterKayako { get; set; } = false;
    public bool AutoNewTabAfterExcel { get; set; } = true;
    public bool QuickCopy { get; set; } = true;
    public bool CleanWhitespace { get; set; } = true;
    /// <summary>Traži od Windowsa da kopirani tekst ne ulazi u clipboard istoriju (Win+V) i sinhronizaciju.</summary>
    public bool ExcludeFromClipboardHistory { get; set; } = true;
}

public sealed class MenuSettings
{
    public static readonly string[] DefaultCategories =
        { "HD", "TP", "NET", "IPTV", "VOIP", "NET+IPTV", "NET+VOIP", "IPTV+VOIP", "NZT", "Telekom", "Korisnik" };
    public static readonly string[] DefaultStatuses =
        { "Resen", "In progress", "Pozvati", "Druga smena", "Izdat teren", "PRESEK" };
    public static readonly string[] DefaultCalled = { "Da" };
    public static readonly IReadOnlyDictionary<string, string> DefaultColors = new Dictionary<string, string>
    {
        ["Resen"] = "#22C55E",
        ["In progress"] = "#3B82F6",
        ["Pozvati"] = "#EAB308",
        ["Druga smena"] = "#F97316",
        ["Izdat teren"] = "#A855F7",
        ["PRESEK"] = "#EF4444",
    };
    public const string DefaultNoStatusColor = "#9CA3AF";

    public List<string> Categories { get; set; } = DefaultCategories.ToList();
    public List<string> Statuses { get; set; } = DefaultStatuses.ToList();
    public List<string> Called { get; set; } = DefaultCalled.ToList();
    public Dictionary<string, string> StatusColors { get; set; } = new(DefaultColors);
    public string NoStatusColor { get; set; } = DefaultNoStatusColor;

    public string ColorFor(string? status)
    {
        if (string.IsNullOrEmpty(status)) return NoStatusColor;
        return StatusColors.TryGetValue(status, out var c) ? c : NoStatusColor;
    }
}

public sealed class ShortcutSettings
{
    public bool Enabled { get; set; } = true;
    public bool GlobalEnabled { get; set; } = false;
    public Dictionary<string, string> Local { get; set; } = new(ShortcutActions.DefaultLocal);
    public Dictionary<string, string> Global { get; set; } = ShortcutActions.DefaultLocal.Keys.ToDictionary(k => k, _ => "");
}

public sealed class NotificationSettings
{
    public bool CopyToastEnabled { get; set; } = true;
    public double CopyToastSeconds { get; set; } = 2;
}

public sealed class StorageSettings
{
    /// <summary>Broj dana čuvanja istorije; 0 = automatsko brisanje isključeno. Podrazumevano 1 (24 sata).</summary>
    public int RetentionDays { get; set; } = 1;
}

public sealed class UpdateSettings
{
    /// <summary>Automatska provera ažuriranja pri pokretanju i na svakih nekoliko sati (instalacija uvek traži potvrdu).</summary>
    public bool AutoCheck { get; set; } = true;
    /// <summary>Verzija koju je korisnik izabrao da preskoči (ne prikazuje se obaveštenje za nju).</summary>
    public string? SkippedVersion { get; set; }
}

public enum ThemeMode { System, Light, Dark }

public sealed class AppearanceSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public bool Compact { get; set; } = false;
}

public sealed class WindowPlacement
{
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public int Width { get; set; } = 0;
    public int Height { get; set; } = 0;
    public bool Maximized { get; set; }
}

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralSettings General { get; set; } = new();
    public MenuSettings Menus { get; set; } = new();
    public CopyFormats Formats { get; set; } = new();
    public ShortcutSettings Shortcuts { get; set; } = new();
    public List<TextReplacement> Replacements { get; set; } = DefaultReplacements();
    public bool ReplacementsEnabled { get; set; } = true;
    public List<NoteTemplate> Templates { get; set; } = DefaultTemplates();
    public StorageSettings Storage { get; set; } = new();
    public NotificationSettings Notifications { get; set; } = new();
    public AppearanceSettings Appearance { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();
    /// <summary>Stanje prozora — ne izvozi se.</summary>
    public WindowPlacement Window { get; set; } = new();

    public static List<NoteTemplate> DefaultTemplates() => new()
    {
        new() { Name = "Završen teren", Text = "TEREN ZAVRŠEN [TEREN]:" },
        new() { Name = "Korisnik nedostupan", Text = "Korisnik pozvan, ne javlja se." },
        new() { Name = "Provera usluge", Text = "Izvršena provera, usluga radi uredno." },
    };

    public static List<TextReplacement> DefaultReplacements() => new()
    {
        new() { Abbreviation = "knd", Text = "Korisnik pozvan, ne javlja se." },
        new() { Abbreviation = "ur", Text = "Usluga radi uredno." },
        new() { Abbreviation = "rt", Text = "Izvršen restart uređaja." },
        new() { Abbreviation = "it", Text = "Izdat teren." },
        new() { Abbreviation = "tz", Text = "TEREN ZAVRŠEN [TEREN]:" },
    };
}
