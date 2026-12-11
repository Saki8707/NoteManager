using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using NoteManager.Core.Shortcuts;
using NoteManager.Core.Text;

namespace NoteManager.Core.Config;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16,
    };

    public static readonly JsonSerializerOptions Compact = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };
}

public static class AtomicFile
{
    /// <summary>Upisuje u privremeni fajl, flush na disk, pa atomski zamenjuje ciljni fajl.</summary>
    public static void WriteAllText(string path, string content)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        using (var sw = new StreamWriter(fs, new System.Text.UTF8Encoding(false)))
        {
            sw.Write(content);
            sw.Flush();
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }
}

public static partial class SettingsValidator
{
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")] private static partial Regex ColorRx();

    /// <summary>Popunjava null vrednosti podrazumevanim (stari/oštećeni fajlovi).</summary>
    public static AppSettings Normalize(AppSettings s)
    {
        s.General ??= new();
        s.Menus ??= new();
        s.Menus.Categories ??= MenuSettings.DefaultCategories.ToList();
        s.Menus.Statuses ??= MenuSettings.DefaultStatuses.ToList();
        s.Menus.Called ??= MenuSettings.DefaultCalled.ToList();
        s.Menus.StatusColors ??= new(MenuSettings.DefaultColors);
        s.Menus.NoStatusColor ??= MenuSettings.DefaultNoStatusColor;
        s.Formats ??= new();
        s.Formats.Crm ??= Formatting.FormatEngine.DefaultCrm;
        s.Formats.Kayako ??= Formatting.FormatEngine.DefaultKayako;
        s.Formats.ExcelColumns ??= Formatting.FormatEngine.DefaultExcelColumns.ToList();
        s.Shortcuts ??= new();
        s.Shortcuts.Local ??= new(ShortcutActions.DefaultLocal);
        s.Shortcuts.Global ??= new();
        foreach (var (id, _) in ShortcutActions.All)
        {
            if (!s.Shortcuts.Local.ContainsKey(id)) s.Shortcuts.Local[id] = ShortcutActions.DefaultLocal.GetValueOrDefault(id, "");
            if (!s.Shortcuts.Global.ContainsKey(id)) s.Shortcuts.Global[id] = "";
        }
        s.Replacements ??= new();
        s.Templates ??= new();
        s.Storage ??= new();
        s.Notifications ??= new();
        s.Appearance ??= new();
        s.Updates ??= new();
        s.Window ??= new();
        return s;
    }

    public static List<string> Validate(AppSettings s)
    {
        var e = new List<string>();
        void Menu(string name, List<string>? list)
        {
            if (list == null) { e.Add($"{name}: nedostaje lista."); return; }
            if (list.Count > 200) e.Add($"{name}: previše opcija.");
            foreach (var o in list)
            {
                if (string.IsNullOrWhiteSpace(o)) e.Add($"{name}: prazna opcija nije dozvoljena (prazna vrednost je uvek dostupna).");
                else if (o.Length > 100) e.Add($"{name}: opcija \"{o[..20]}…\" je predugačka.");
                else if (o != o.Trim()) e.Add($"{name}: opcija \"{o}\" ima spoljne razmake.");
            }
            foreach (var d in list.Where(x => x != null).GroupBy(x => x.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                e.Add($"{name}: opcija \"{d.Key}\" se ponavlja.");
        }
        Menu("Kategorije", s.Menus?.Categories);
        Menu("Statusi", s.Menus?.Statuses);
        Menu("Pozvan", s.Menus?.Called);
        if (s.Menus?.StatusColors != null)
            foreach (var kv in s.Menus.StatusColors)
                if (kv.Value == null || !ColorRx().IsMatch(kv.Value)) e.Add($"Boja za \"{kv.Key}\" nije u formatu #RRGGBB.");
        if (s.Menus?.NoStatusColor != null && !ColorRx().IsMatch(s.Menus.NoStatusColor)) e.Add("Boja za \"bez statusa\" nije u formatu #RRGGBB.");

        if (s.Formats == null) e.Add("Copy formati nedostaju.");
        else
        {
            if (s.Formats.Crm == null || s.Formats.Crm.Length > 5000) e.Add("CRM format je neispravan.");
            if (s.Formats.Kayako == null || s.Formats.Kayako.Length > 5000) e.Add("Kayako format je neispravan.");
            if (s.Formats.ExcelColumns == null || s.Formats.ExcelColumns.Count == 0 || s.Formats.ExcelColumns.Count > 50)
                e.Add("Excel format mora imati 1–50 kolona.");
            else if (s.Formats.ExcelColumns.Any(c => c == null || c.Length > 2000)) e.Add("Excel kolona je neispravna.");
        }

        if (s.Shortcuts != null)
        {
            foreach (var map in new[] { s.Shortcuts.Local, s.Shortcuts.Global })
            {
                if (map == null) continue;
                foreach (var kv in map)
                {
                    if (!ShortcutActions.All.Any(a => a.Id == kv.Key)) e.Add($"Nepoznata akcija prečice: {kv.Key}.");
                    if (!string.IsNullOrEmpty(kv.Value) && !KeyChord.TryParse(kv.Value, out _)) e.Add($"Neispravna prečica: {kv.Value}.");
                }
            }
        }

        if (s.Replacements != null)
        {
            foreach (var r in s.Replacements)
            {
                if (r == null) { e.Add("Prazna zamena teksta."); continue; }
                if (!TextExpander.IsValidAbbreviation(r.Abbreviation)) e.Add($"Skraćenica \"{r.Abbreviation}\" nije ispravna (samo slova, cifre i _).");
                if (r.Text == null || r.Text.Length > 5000) e.Add($"Tekst zamene za \"{r.Abbreviation}\" je neispravan.");
            }
            foreach (var d in TextExpander.DuplicateAbbreviations(s.Replacements.Where(x => x != null)))
                e.Add($"Skraćenica \"{d}\" se ponavlja.");
        }
        if (s.Templates != null)
            foreach (var t in s.Templates)
                if (t == null || string.IsNullOrWhiteSpace(t.Name) || t.Text == null || t.Name.Length > 200 || t.Text.Length > 10000)
                    e.Add("Šablon ima neispravan naziv ili tekst.");

        if (s.Storage != null && (s.Storage.RetentionDays < 0 || s.Storage.RetentionDays > 3650))
            e.Add("Rok čuvanja istorije mora biti 0–3650 dana.");
        if (s.Notifications != null && (s.Notifications.CopyToastSeconds < 0.5 || s.Notifications.CopyToastSeconds > 30))
            e.Add("Trajanje obaveštenja mora biti 0,5–30 sekundi.");
        return e;
    }
}

public sealed class SettingsStore
{
    public string FilePath { get; }
    public SettingsStore(string filePath) { FilePath = filePath; }

    public AppSettings Load(out string? warning)
    {
        warning = null;
        if (!File.Exists(FilePath)) return SettingsValidator.Normalize(new AppSettings());
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json.Options) ?? new AppSettings();
            SettingsValidator.Normalize(s);
            var errors = SettingsValidator.Validate(s);
            if (errors.Count > 0)
            {
                warning = "Podešavanja sadrže neispravne vrednosti; neispravni delovi su vraćeni na podrazumevane: " + string.Join(" ", errors.Take(3));
                Repair(s);
            }
            return s;
        }
        catch (Exception)
        {
            try { File.Copy(FilePath, FilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { }
            warning = "Fajl sa podešavanjima je oštećen. Učitana su podrazumevana podešavanja (oštećeni fajl je sačuvan kao rezervna kopija).";
            return SettingsValidator.Normalize(new AppSettings());
        }
    }

    private static void Repair(AppSettings s)
    {
        var d = new AppSettings();
        if (SettingsValidator.Validate(new AppSettings { Menus = s.Menus }).Count > 0) s.Menus = d.Menus;
        if (SettingsValidator.Validate(new AppSettings { Formats = s.Formats }).Count > 0) s.Formats = d.Formats;
        if (SettingsValidator.Validate(new AppSettings { Shortcuts = s.Shortcuts }).Count > 0) s.Shortcuts = d.Shortcuts;
        if (SettingsValidator.Validate(new AppSettings { Replacements = s.Replacements }).Count > 0) s.Replacements = d.Replacements;
        if (SettingsValidator.Validate(new AppSettings { Templates = s.Templates }).Count > 0) s.Templates = d.Templates;
        if (SettingsValidator.Validate(new AppSettings { Storage = s.Storage }).Count > 0) s.Storage = d.Storage;
        if (SettingsValidator.Validate(new AppSettings { Notifications = s.Notifications }).Count > 0) s.Notifications = d.Notifications;
    }

    public void Save(AppSettings s) => AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(s, Json.Options));

    public string Backup()
    {
        var path = FilePath + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json";
        if (File.Exists(FilePath)) File.Copy(FilePath, path, true);
        return path;
    }
}

/// <summary>Izvoz/uvoz konfiguracije. Ne sadrži istoriju, tabove, INC brojeve iz unosa, napomene ni ključeve.</summary>
public static class ConfigTransfer
{
    public const string FormatId = "NoteManager.Config";

    public sealed class ExportDocument
    {
        public string Format { get; set; } = FormatId;
        public int SchemaVersion { get; set; } = AppSettings.CurrentSchemaVersion;
        public string ExportedAt { get; set; } = "";
        public ExportedSettings Settings { get; set; } = new();
    }

    public sealed class ExportedSettings
    {
        public GeneralSettings General { get; set; } = new();
        public MenuSettings Menus { get; set; } = new();
        public Formatting.CopyFormats Formats { get; set; } = new();
        public ShortcutSettings Shortcuts { get; set; } = new();
        public List<TextReplacement> Replacements { get; set; } = new();
        public bool ReplacementsEnabled { get; set; } = true;
        public List<NoteTemplate> Templates { get; set; } = new();
        public StorageSettings Storage { get; set; } = new();
        public NotificationSettings Notifications { get; set; } = new();
        public AppearanceSettings Appearance { get; set; } = new();
        public UpdateSettings? Updates { get; set; }
    }

    public static string Export(AppSettings s)
    {
        var doc = new ExportDocument
        {
            ExportedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd"),
            Settings = new ExportedSettings
            {
                General = s.General, Menus = s.Menus, Formats = s.Formats, Shortcuts = s.Shortcuts,
                Replacements = s.Replacements, ReplacementsEnabled = s.ReplacementsEnabled, Templates = s.Templates,
                Storage = s.Storage, Notifications = s.Notifications, Appearance = s.Appearance,
                Updates = new UpdateSettings { AutoCheck = s.Updates.AutoCheck },
            }
        };
        return JsonSerializer.Serialize(doc, Json.Options);
    }

    public sealed record ImportResult(AppSettings? Settings, List<string> Errors, List<string> Warnings);

    /// <summary>Proverava strukturu, verziju šeme i vrednosti. Ne izvršava ništa iz fajla.</summary>
    public static ImportResult Parse(string json, AppSettings current)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        if (json.Length > 5_000_000) { errors.Add("Fajl je prevelik."); return new(null, errors, warnings); }
        JsonNode? root;
        try { root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 16 }); }
        catch (Exception ex) { errors.Add("Fajl nije ispravan JSON: " + ex.Message); return new(null, errors, warnings); }
        if (root is not JsonObject obj) { errors.Add("Neočekivana struktura fajla."); return new(null, errors, warnings); }
        if ((string?)obj["format"] != FormatId) { errors.Add("Fajl nije izvoz Note Manager podešavanja."); return new(null, errors, warnings); }
        int version;
        try { version = (int?)obj["schemaVersion"] ?? -1; } catch { version = -1; }
        if (version < 1) { errors.Add("Nedostaje ili je neispravna verzija šeme."); return new(null, errors, warnings); }
        if (version > AppSettings.CurrentSchemaVersion)
        { errors.Add($"Fajl je iz novije verzije aplikacije (šema {version}); podržana je šema {AppSettings.CurrentSchemaVersion}."); return new(null, errors, warnings); }

        ExportDocument? doc;
        try { doc = obj.Deserialize<ExportDocument>(Json.Strict); }
        catch (Exception ex) { errors.Add("Struktura fajla nije ispravna: " + ex.Message); return new(null, errors, warnings); }
        if (doc?.Settings == null) { errors.Add("Fajl ne sadrži podešavanja."); return new(null, errors, warnings); }

        var es = doc.Settings;
        var s = new AppSettings
        {
            General = es.General, Menus = es.Menus, Formats = es.Formats, Shortcuts = es.Shortcuts,
            Replacements = es.Replacements, ReplacementsEnabled = es.ReplacementsEnabled, Templates = es.Templates,
            Storage = es.Storage, Notifications = es.Notifications, Appearance = es.Appearance,
            Updates = es.Updates ?? new UpdateSettings { AutoCheck = current.Updates.AutoCheck },
            Window = current.Window,
        };
        // validacija pre normalizacije, da se null vrednosti prijave
        if (es.Menus == null || es.Formats == null) errors.Add("Nedostaju meniji ili Copy formati.");
        SettingsValidator.Normalize(s);
        errors.AddRange(SettingsValidator.Validate(s));
        foreach (var (chord, actions) in ShortcutConflicts.FindDuplicates(s.Shortcuts.Local))
            warnings.Add($"Prečica {chord} je dodeljena za više akcija: {string.Join(", ", actions.Select(ShortcutActions.Label))}.");
        var removedCats = current.Menus.Categories.Except(s.Menus.Categories).ToList();
        var removedStatuses = current.Menus.Statuses.Except(s.Menus.Statuses).ToList();
        if (removedCats.Count > 0 || removedStatuses.Count > 0)
            warnings.Add("Uvoz uklanja neke opcije menija; postojeći unosi i istorija zadržavaju stare vrednosti.");
        return new(errors.Count == 0 ? s : null, errors, warnings);
    }
}
