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

    public sealed record Result(bool Skipped, string? SkipReason, bool RemovedDir, List<string> RemovedShortcuts, bool RemovedUninstallKey);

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

        foreach (var lnk in ShortcutPaths)
        {
            try
            {
                if (File.Exists(lnk) && string.Equals(ShortcutTarget(lnk), LegacyExe, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(lnk);
                    removedLinks.Add(lnk);
                }
            }
            catch { /* prečica se preskače */ }
        }

        bool removedKey = false;
        try
        {
            using var parent = Registry.CurrentUser.OpenSubKey(UninstallParentKey, writable: true);
            using var sub = parent?.OpenSubKey(UninstallKeyName);
            var loc = sub?.GetValue("InstallLocation") as string;
            // briše se samo unos stare instalacije (InstallLocation = stari folder ili ga nema)
            if (sub != null && (loc == null || string.Equals(Full(loc), legacy, StringComparison.OrdinalIgnoreCase)))
            {
                sub.Dispose();
                parent!.DeleteSubKeyTree(UninstallKeyName, false);
                removedKey = true;
            }
        }
        catch { }

        bool removedDir = false;
        if (Directory.Exists(legacy) && File.Exists(Path.Combine(legacy, "NoteManager.exe")))
        {
            try { Directory.Delete(legacy, true); removedDir = true; } catch { }
        }
        return new(false, null, removedDir, removedLinks, removedKey);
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
