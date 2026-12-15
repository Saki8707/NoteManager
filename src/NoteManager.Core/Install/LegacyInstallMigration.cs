using System.Runtime.Versioning;
using Microsoft.Win32;

namespace NoteManager.Core.Install;

/// <summary>
/// Prelazak sa stare instalacije (installer/Install.cmd → %LOCALAPPDATA%\Programs\NoteManager) na
/// Velopack instalaciju. Uklanja SAMO stari program, njegov unos u „Aplikacije“ i prečice koje
/// pokazuju na stari program. Korisnički podaci (%LOCALAPPDATA%\NoteManager) se nikada ne diraju.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class LegacyInstallMigration
{
    public required string LegacyDir { get; init; }
    public required string DataDir { get; init; }
    public IReadOnlyList<string> ShortcutPaths { get; init; } = Array.Empty<string>();
    /// <summary>Putanja ključa (u HKCU) ispod kog je unos za deinstalaciju.</summary>
    public string UninstallParentKey { get; init; } = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    public string UninstallKeyName { get; init; } = "NoteManager";
    /// <summary>Folder programa koji se upravo izvršava (stari folder se ne briše ako je to on).</summary>
    public string? CurrentExeDir { get; init; }
    /// <summary>Da li je stari program trenutno pokrenut (tada se ništa ne dira; pokušava se ponovo kasnije).</summary>
    public Func<string, bool> IsRunning { get; init; } = _ => false;
    public Func<string, string?> ShortcutTarget { get; init; } = ReadShortcutTarget;

    public sealed record Result(bool Skipped, string? SkipReason, bool RemovedDir, List<string> RemovedShortcuts, bool RemovedUninstallKey)
    {
        /// <summary>Greška pri brisanju unosa iz „Aplikacija“ (ako je bilo), da bi se upisala u dnevnik.</summary>
        public Exception? RegistryError { get; init; }
        public Exception? DirectoryError { get; init; }
        public bool FolderFound { get; init; }
        public bool KeyFound { get; init; }
        public bool KeyMatched { get; init; }
        public int ShortcutsChecked { get; init; }
        public List<string> ShortcutErrors { get; init; } = new();

        /// <summary>Red za dnevnik — samo imena prečica i tipovi grešaka, bez putanja.</summary>
        public string ForLog() =>
            $"skipped={Skipped}{(SkipReason != null ? " reason=\"" + SkipReason + "\"" : "")} folderFound={FolderFound} folderRemoved={RemovedDir} " +
            $"keyFound={KeyFound} keyMatched={KeyMatched} keyRemoved={RemovedUninstallKey} shortcutsChecked={ShortcutsChecked} shortcutsRemoved={RemovedShortcuts.Count} " +
            $"regError={(RegistryError == null ? "-" : RegistryError.GetType().Name + ": " + RegistryError.Message)} " +
            $"dirError={(DirectoryError == null ? "-" : DirectoryError.GetType().Name)} shortcutErrors={(ShortcutErrors.Count == 0 ? "-" : string.Join(",", ShortcutErrors))}";
    }

    /// <summary>
    /// Da li ima šta da se ukloni: stari program ILI unos stare instalacije u „Aplikacijama“.
    /// (Unos može ostati i kada je folder već obrisan, pa se proverava odvojeno.)
    /// </summary>
    public bool HasLegacyLeftovers() => CheckLeftovers().Found;

    /// <summary>Isto kao <see cref="HasLegacyLeftovers"/>, ali vraća i opis za dnevnik (uključujući grešku, ako je bilo).</summary>
    public (bool Found, string Details) CheckLeftovers()
    {
        bool exe = File.Exists(Path.Combine(LegacyDir, "NoteManager.exe"));
        try
        {
            using var sub = Registry.CurrentUser.OpenSubKey(UninstallParentKey + "\\" + UninstallKeyName);
            var loc = sub?.GetValue("InstallLocation") as string;
            bool keyMatch = sub != null && loc != null &&
                   string.Equals(Path.GetFullPath(loc).TrimEnd('\\'), Path.GetFullPath(LegacyDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            return (exe || keyMatch, $"program={exe} keyFound={sub != null} keyMatched={keyMatch}");
        }
        catch (Exception ex) { return (exe, $"program={exe} keyCheckError={ex.GetType().Name}: {ex.Message}"); }
    }

    public string LegacyExe => Path.Combine(LegacyDir, "NoteManager.exe");

    public Result Run()
    {
        var removedLinks = new List<string>();
        string Full(string p) => Path.GetFullPath(p).TrimEnd('\\');
        var legacy = Full(LegacyDir);
        var data = Full(DataDir);

        // bezbednosne provere: nikada ne brisati podatke ni folder koji nije stara instalacija
        if (string.Equals(legacy, data, StringComparison.OrdinalIgnoreCase) ||
            data.StartsWith(legacy + "\\", StringComparison.OrdinalIgnoreCase) ||
            legacy.StartsWith(data + "\\", StringComparison.OrdinalIgnoreCase))
            return new(true, "Folder stare instalacije se preklapa sa folderom podataka.", false, removedLinks, false);
        if (CurrentExeDir != null && string.Equals(Full(CurrentExeDir), legacy, StringComparison.OrdinalIgnoreCase))
            return new(true, "Aplikacija se izvršava iz stare instalacije.", false, removedLinks, false);
        if (IsRunning(LegacyExe))
            return new(true, "Stara verzija je pokrenuta.", false, removedLinks, false);

        var shortcutErrors = new List<string>();
        int checkedLinks = 0;
        foreach (var lnk in ShortcutPaths)
        {
            try
            {
                if (!File.Exists(lnk)) continue;
                checkedLinks++;
                if (string.Equals(ShortcutTarget(lnk), LegacyExe, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(lnk);
                    removedLinks.Add(lnk);
                }
            }
            catch (Exception ex) { shortcutErrors.Add(ex.GetType().Name); }
        }

        bool removedKey = false, keyFound = false, match = false;
        bool folderFound = Directory.Exists(legacy) && File.Exists(Path.Combine(legacy, "NoteManager.exe"));
        Exception? regError = null;
        try
        {
            using (var sub = Registry.CurrentUser.OpenSubKey(UninstallParentKey + "\\" + UninstallKeyName))
            {
                keyFound = sub != null;
                var loc = sub?.GetValue("InstallLocation") as string;
                // briše se samo unos stare instalacije (InstallLocation = stari folder ili ga nema)
                match = sub != null && (loc == null || string.Equals(Full(loc), legacy, StringComparison.OrdinalIgnoreCase));
            }
            if (match)
            {
                using var parent = Registry.CurrentUser.OpenSubKey(UninstallParentKey, writable: true)
                    ?? throw new InvalidOperationException("Ključ za Aplikacije nije moguće otvoriti za pisanje.");
                parent.DeleteSubKeyTree(UninstallKeyName, false);
                using var check = Registry.CurrentUser.OpenSubKey(UninstallParentKey + "\\" + UninstallKeyName);
                if (check != null) throw new InvalidOperationException("Unos u Aplikacijama i dalje postoji posle brisanja.");
                removedKey = true;
            }
        }
        catch (Exception ex) { regError = ex; }

        bool removedDir = false;
        Exception? dirError = null;
        if (Directory.Exists(legacy) && File.Exists(Path.Combine(legacy, "NoteManager.exe")))
        {
            try { Directory.Delete(legacy, true); removedDir = true; } catch (Exception ex) { dirError = ex; }
        }
        return new(false, null, removedDir, removedLinks, removedKey)
        {
            RegistryError = regError, DirectoryError = dirError, FolderFound = folderFound, KeyFound = keyFound, KeyMatched = match,
            ShortcutsChecked = checkedLinks, ShortcutErrors = shortcutErrors,
        };
    }

    public static string? ReadShortcutTarget(string lnk)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic sc = shell.CreateShortcut(lnk);
            return (string)sc.TargetPath;
        }
        catch { return null; }
    }
}
