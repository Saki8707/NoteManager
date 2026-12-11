using Microsoft.Win32;

namespace NoteManager.App.Services;

/// <summary>
/// Radnje pri instalaciji/deinstalaciji preko Velopack-a. Korisnički podaci
/// (%LOCALAPPDATA%\NoteManager) se nikada ne brišu niti premeštaju.
/// </summary>
internal static class InstallHooks
{
    private static string LegacyDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NoteManager");
    private const string LegacyUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NoteManager";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// Prelazak sa stare instalacije (Install.cmd) na Setup.exe: uklanja stari program, njegov unos u
    /// „Aplikacije“ i prečice koje pokazuju na stari program. Podaci ostaju.
    /// </summary>
    public static void RemoveLegacyInstall()
    {
        try
        {
            var legacyExe = Path.Combine(LegacyDir, "NoteManager.exe");
            // stara verzija je još pokrenuta → ne diraj je sada (pokušaće se pri sledećem pokretanju)
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("NoteManager"))
            {
                try { if (string.Equals(p.MainModule?.FileName, legacyExe, StringComparison.OrdinalIgnoreCase)) return; }
                catch { }
            }
            foreach (var lnk in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Note Manager.lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Note Manager.lnk"),
            })
            {
                if (File.Exists(lnk) && string.Equals(ShortcutTarget(lnk), legacyExe, StringComparison.OrdinalIgnoreCase))
                    File.Delete(lnk);
            }
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", true))
                if (k?.OpenSubKey("NoteManager") != null) k.DeleteSubKeyTree("NoteManager", false);
            if (Directory.Exists(LegacyDir) && !string.Equals(Path.GetDirectoryName(Environment.ProcessPath), LegacyDir, StringComparison.OrdinalIgnoreCase))
                Directory.Delete(LegacyDir, true);
        }
        catch (Exception ex) { Log.Error("legacy-migration", ex); }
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

    private static string? ShortcutTarget(string lnk)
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
