using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using NoteManager.Core.Config;

namespace NoteManager.Core.Data;

/// <summary>
/// Rezervna kopija podataka pre ažuriranja, sa proverom:
/// (1) baza: integrity_check = ok, isti broj tabova/istorije/statistike/zatvorenih tabova kao živa baza,
///     isto vreme poslednje izmene (aktuelnost) i svi zapisi se dešifruju;
/// (2) settings.json i key.dat: bajt po bajt isti kao originali, settings.json se uspešno učitava.
/// Kopija se pravi iz baze koju aplikacija stvarno koristi (VACUUM INTO), pa sadrži stvarne i aktuelne podatke.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DataBackup
{
    public sealed record Result(bool Ok, string? Error, string? Folder);

    public static Result CreateAndVerify(NoteDatabase db, DataProtector protector, string dataDir, string destDir)
    {
        try
        {
            if (Directory.Exists(destDir) && Directory.EnumerateFileSystemEntries(destDir).Any())
                return new(false, "folder za kopiju nije prazan", destDir);
            Directory.CreateDirectory(destDir);

            var before = db.GetCounts();
            db.BackupTo(Path.Combine(destDir, "notemanager.db"));
            var after = db.GetCounts();
            if (before != after) return new(false, "podaci su se menjali tokom kopiranja", destDir);

            foreach (var f in new[] { "settings.json", "key.dat" })
            {
                var src = Path.Combine(dataDir, f);
                if (!File.Exists(src)) return new(false, f + " ne postoji", destDir);
                File.Copy(src, Path.Combine(destDir, f), overwrite: false);
                if (!SameBytes(src, Path.Combine(destDir, f))) return new(false, f + " se razlikuje od originala", destDir);
            }

            var store = new SettingsStore(Path.Combine(destDir, "settings.json"));
            store.Load(out var warning);
            if (warning != null) return new(false, "settings.json u kopiji nije ispravan", destDir);

            var keyCopy = DataProtector.LoadOrCreate(Path.Combine(destDir, "key.dat"));
            var inspect = NoteDatabase.InspectReadOnly(Path.Combine(destDir, "notemanager.db"), keyCopy);
            if (!string.Equals(inspect.Integrity, "ok", StringComparison.OrdinalIgnoreCase)) return new(false, "integritet baze u kopiji: " + inspect.Integrity, destDir);
            if (inspect.Counts != after) return new(false, $"kopija nije potpuna (tabovi {inspect.Counts.Tabs}/{after.Tabs}, istorija {inspect.Counts.History}/{after.History}, statistika {inspect.Counts.Stats}/{after.Stats})", destDir);
            if (inspect.UnreadableTabs + inspect.UnreadableHistory > 0) return new(false, "deo zapisa u kopiji nije čitljiv ključem iz kopije", destDir);
            return new(true, null, destDir);
        }
        catch (Exception ex) { return new(false, ex.GetType().Name, destDir); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); }
    }

    private static bool SameBytes(string a, string b)
    {
        using var fa = File.OpenRead(a);
        using var fb = File.OpenRead(b);
        return fa.Length == fb.Length && SHA256.HashData(fa).AsSpan().SequenceEqual(SHA256.HashData(fb));
    }

    /// <summary>Ostavlja poslednjih <paramref name="keep"/> kopija pre ažuriranja (nikad ne briše poslednju uspešnu).</summary>
    public static void Prune(string backupsRoot, int keep)
    {
        try
        {
            var root = new DirectoryInfo(backupsRoot);
            if (!root.Exists) return;
            foreach (var d in root.GetDirectories("pre-update-*").OrderByDescending(d => d.CreationTimeUtc).Skip(Math.Max(1, keep)))
                d.Delete(true);
        }
        catch { }
    }
}

/// <summary>
/// Da li je proces pokrenut unutar paketa druge aplikacije (npr. iz Claude desktop aplikacije). Tada Windows
/// preusmerava %LOCALAPPDATA% i deo registra u privatnu kopiju tog paketa, pa podaci ne bi bili tamo gde
/// ih korisnik očekuje. Note Manager nije MSIX paket, pa u normalnom radu nema identitet paketa.
/// </summary>
public static class ProcessContext
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, char[]? name);

    private const int AppModelErrorNoPackage = 15700;

    public static string? CurrentPackageName()
    {
        try
        {
            int len = 0;
            int rc = GetCurrentPackageFullName(ref len, null);
            if (rc == AppModelErrorNoPackage) return null;
            var buf = new char[Math.Max(1, len)];
            rc = GetCurrentPackageFullName(ref len, buf);
            return rc == 0 ? new string(buf, 0, Math.Max(0, len - 1)) : null;
        }
        catch { return null; }
    }

    public static bool IsInsideForeignPackage => CurrentPackageName() != null;

    /// <summary>
    /// Direktna provera preusmeravanja %LOCALAPPDATA%: upisuje privremeni probni fajl i proverava da li se
    /// pojavio u privatnoj kopiji nekog paketa (…\Packages\&lt;paket&gt;\LocalCache\Local\). Radi i kada proces
    /// nema identitet paketa, a Windows ga ipak preusmerava. Vraća ime paketa ili null.
    /// </summary>
    public static string? RedirectingPackage(string? localAppData = null)
    {
        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var probeName = "nm-redirect-probe-" + Guid.NewGuid().ToString("N") + ".tmp";
        var probe = Path.Combine(localAppData, probeName);
        try
        {
            File.WriteAllText(probe, "x");
            var packages = Path.Combine(localAppData, "Packages");
            if (!Directory.Exists(packages)) return null;
            foreach (var pkg in Directory.EnumerateDirectories(packages))
            {
                if (File.Exists(Path.Combine(pkg, "LocalCache", "Local", probeName)))
                    return Path.GetFileName(pkg);
            }
            return null;
        }
        catch { return null; }
        finally { try { File.Delete(probe); } catch { } }
    }

    /// <summary>Ime paketa koji utiče na ovaj proces (identitet ili preusmeravanje), ili null ako je sve normalno.</summary>
    public static string? ForeignContext() => CurrentPackageName() ?? RedirectingPackage();
}
