using NoteManager.Core.Config;
using NoteManager.Core.Data;

namespace NoteManager.App.Services;

/// <summary>Putanje, podešavanja, baza i dnevnik grešaka (bez sadržaja unosa).</summary>
internal sealed class AppServices : IDisposable
{
    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("NOTEMANAGER_DATA_DIR") is { Length: > 0 } d ? d :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NoteManager");

    public string SettingsPath => Path.Combine(DataDir, "settings.json");
    public string DbPath => Path.Combine(DataDir, "notemanager.db");
    public string KeyPath => Path.Combine(DataDir, "key.dat");
    public static string LogPath => Path.Combine(DataDir, "logs", "errors.log");

    /// <summary>Dnevnik ažuriranja i prelaska sa stare instalacije (logs\update.log) — bez sadržaja unosa.</summary>
    public static NoteManager.Core.Updates.FileUpdateLog UpdateLog { get; } = new(Path.Combine(DataDir, "logs", "update.log"));

    public SettingsStore SettingsStore { get; }
    public AppSettings Settings { get; set; }
    public NoteDatabase Db { get; }
    public DataProtector Protector { get; }
    public string? StartupWarning { get; private set; }

    /// <summary>
    /// Aplikacija je pokrenuta iz paketa druge aplikacije (npr. Claude desktop) — Windows tada preusmerava
    /// %LOCALAPPDATA% u privatnu kopiju, pa ovo NISU korisnikovi stvarni podaci. Ažuriranje je tada isključeno.
    /// </summary>
    public static string? ForeignPackage { get; } = ProcessContext.ForeignContext();

    private readonly SemaphoreSlim _settingsGate = new(1, 1);

    public AppServices()
    {
        Directory.CreateDirectory(DataDir);
        SettingsStore = new SettingsStore(SettingsPath);
        Settings = SettingsStore.Load(out var w);
        StartupWarning = w;
        if (ForeignPackage != null)
        {
            UpdateLog.Write("startup-foreign-package", "pokrenuto unutar paketa druge aplikacije; podaci se preusmeravaju");
            StartupWarning = (StartupWarning + " Note Manager je pokrenut iz druge aplikacije, pa Windows podatke možda čuva u odvojenoj kopiji. Zatvorite ga i pokrenite prečicom sa radne površine ili iz Start menija. Ažuriranje je u ovom režimu isključeno.").Trim();
        }
        var protector = DataProtector.LoadOrCreate(KeyPath);
        Protector = protector;
        try
        {
            Db = new NoteDatabase(DbPath, protector);
            var integrity = Db.GetIntegrity();
            if (integrity != "ok") StartupWarning = (StartupWarning + " Provera baze je prijavila problem.").Trim();
        }
        catch (Exception ex)
        {
            // Oštećena baza: sačuvaj je sa strane i kreni sa novom (podaci se ne brišu).
            Log.Error("db-open", ex);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            foreach (var f in new[] { DbPath, DbPath + "-wal", DbPath + "-shm" })
                if (File.Exists(f)) File.Move(f, f + ".damaged-" + stamp);
            Db = new NoteDatabase(DbPath, protector);
            StartupWarning = (StartupWarning + " Baza podataka nije mogla da se otvori; sačuvana je sa strane i kreirana je nova.").Trim();
        }
    }

    /// <summary>Atomski upis podešavanja u pozadini.</summary>
    public async Task<bool> SaveSettingsAsync()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Settings, Json.Options);
        await _settingsGate.WaitAsync();
        try
        {
            await Task.Run(() => AtomicFile.WriteAllText(SettingsPath, json));
            return true;
        }
        catch (Exception ex) { Log.Error("settings-save", ex); return false; }
        finally { _settingsGate.Release(); }
    }

    public void SaveSettingsNow()
    {
        _settingsGate.Wait();
        try { SettingsStore.Save(Settings); }
        catch (Exception ex) { Log.Error("settings-save", ex); }
        finally { _settingsGate.Release(); }
    }

    public void Dispose() => Db.Dispose();
}

/// <summary>Dnevnik grešaka: samo tip greške, kod i mesto — nikada sadržaj napomena ili unosa.</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static void Error(string where, Exception ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AppServices.LogPath)!);
                var fi = new FileInfo(AppServices.LogPath);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                var frame = new System.Diagnostics.StackTrace(ex, false).GetFrame(0)?.GetMethod();
                File.AppendAllText(AppServices.LogPath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {ex.GetType().FullName} 0x{ex.HResult:X8} @ {frame?.DeclaringType?.Name}.{frame?.Name}{Environment.NewLine}");
            }
        }
        catch { /* logovanje nikada ne sme da obori aplikaciju */ }
    }
}
