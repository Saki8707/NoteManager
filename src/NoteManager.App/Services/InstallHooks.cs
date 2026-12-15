using Microsoft.Win32;
using NoteManager.Core.Install;

namespace NoteManager.App.Services;

/// <summary>
/// Radnje pri instalaciji/deinstalaciji preko Velopack-a. Korisnički podaci
/// (%LOCALAPPDATA%\NoteManager) se nikada ne brišu niti premeštaju.
/// Svaki korak se beleži u logs\update.log (bez putanja i sadržaja unosa).
/// </summary>
internal static class InstallHooks
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static LegacyInstallMigration CreateMigration() => new()
    {
        LegacyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NoteManager"),
        DataDir = AppServices.DataDir,
        ShortcutPaths = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Note Manager.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Note Manager.lnk"),
        },
        CurrentExeDir = Path.GetDirectoryName(Environment.ProcessPath),
        IsRunning = exe => System.Diagnostics.Process.GetProcessesByName("NoteManager").Any(p =>
        {
            try { return string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }),
    };

    /// <summary>
    /// Prelazak sa stare instalacije (Install.cmd) na Setup.exe: uklanja stari program, njegov unos u
    /// „Aplikacije“ i prečice koje pokazuju na stari program. Podaci ostaju.
    /// </summary>
    public static void RemoveLegacyInstall() => RemoveLegacyInstall("startup");

    public static void RemoveLegacyInstall(string trigger)
    {
        var log = AppServices.UpdateLog;
        try
        {
            if (AppServices.ForeignPackage != null)
            {
                log.Write("legacy-cleanup", $"trigger={trigger} skipped=foreignPackage");
                return;
            }
            var m = CreateMigration();
            var (found, details) = m.CheckLeftovers();
            log.Write("legacy-check", $"trigger={trigger} found={found} {details}");
            if (!found) return;
            var r = m.Run();
            log.Write("legacy-cleanup", $"trigger={trigger} {r.ForLog()}");
            if (r.Skipped) Log.Error("legacy-migration-skipped", new InvalidOperationException(r.SkipReason));
            if (r.RegistryError != null) Log.Error("legacy-migration-registry", r.RegistryError);
            if (r.DirectoryError != null) Log.Error("legacy-migration-folder", r.DirectoryError);
        }
        catch (Exception ex)
        {
            log.Write("legacy-cleanup-exception", $"trigger={trigger} {ex.GetType().Name}: {ex.Message}");
            Log.Error("legacy-migration", ex);
        }
    }

    /// <summary>Pri deinstalaciji uklanja automatsko pokretanje (podaci ostaju).</summary>
    public static void BeforeUninstall()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key?.GetValue("NoteManager") != null) key.DeleteValue("NoteManager", false);
        }
        catch (Exception ex) { Log.Error("uninstall-hook", ex); }
    }
}
