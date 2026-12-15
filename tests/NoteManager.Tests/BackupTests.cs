using NoteManager.Core.Config;
using NoteManager.Core.Data;
using NoteManager.Core.Models;
using NoteManager.Core.Services;

namespace NoteManager.Tests;

/// <summary>Rezervna kopija pre ažuriranja: stvarni i aktuelni podaci, integritet, prekid ako nije ispravna.</summary>
public class BackupTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string Data => Path.Combine(_dir.Path, "NoteManager");
    private NoteDatabase _db = null!;
    private DataProtector _prot = null!;

    public BackupTests()
    {
        Directory.CreateDirectory(Data);
        _prot = DataProtector.LoadOrCreate(Path.Combine(Data, "key.dat"));
        _db = new NoteDatabase(Path.Combine(Data, "notemanager.db"), _prot);
        new SettingsStore(Path.Combine(Data, "settings.json")).Save(new AppSettings());
        var rec = new CopyRecorder(_db);
        var tabs = new List<TabState>();
        for (int i = 0; i < 3; i++)
        {
            var t = new TabState { Fields = new NoteFields { User = "u" + i, Inc = "INC00000000000" + i, Status = "Resen" } };
            rec.RecordSuccess(t, CopyKind.Crm, "x" + i);
            tabs.Add(t);
        }
        _db.SaveSession(tabs, tabs[0].TabId);
        _db.PushClosedTab(new TabState { Fields = new NoteFields { User = "zatvoren" } });
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    [Fact]
    public void Backup_is_complete_current_and_verified()
    {
        var dest = Path.Combine(Data, "backups", "pre-update-1.1.1-to-1.1.2-test");
        var r = DataBackup.CreateAndVerify(_db, _prot, Data, dest);
        Assert.True(r.Ok, r.Error);
        var i = NoteDatabase.InspectReadOnly(Path.Combine(dest, "notemanager.db"), DataProtector.LoadOrCreate(Path.Combine(dest, "key.dat")));
        Assert.Equal("ok", i.Integrity);
        Assert.Equal(_db.GetCounts(), i.Counts);
        Assert.Equal(3, i.Counts.History);
        Assert.Equal(3, i.Counts.Tabs);
        Assert.Equal(1, i.Counts.ClosedTabs);
        Assert.Equal(0, i.UnreadableTabs + i.UnreadableHistory);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Data, "key.dat")), File.ReadAllBytes(Path.Combine(dest, "key.dat")));
    }

    [Fact]
    public void Backup_reflects_latest_changes()
    {
        var t = new TabState { Fields = new NoteFields { User = "najnoviji" } };
        new CopyRecorder(_db).RecordSuccess(t, CopyKind.Excel, "novo");
        var dest = Path.Combine(Data, "backups", "b2");
        Assert.True(DataBackup.CreateAndVerify(_db, _prot, Data, dest).Ok);
        var i = NoteDatabase.InspectReadOnly(Path.Combine(dest, "notemanager.db"), _prot);
        Assert.Equal(4, i.Counts.History);
        Assert.Equal(_db.GetCounts().LastHistoryUpdate, i.Counts.LastHistoryUpdate);
    }

    [Fact]
    public void Inspect_is_read_only()
    {
        var dbFile = Path.Combine(Data, "copy.db");
        _db.BackupTo(dbFile);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var before = File.ReadAllBytes(dbFile);
        NoteDatabase.InspectReadOnly(dbFile, _prot);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(dbFile));
    }

    [Fact]
    public void Fails_when_settings_or_key_missing_or_folder_not_empty()
    {
        var dest = Path.Combine(_dir.Path, "notempty");
        Directory.CreateDirectory(dest);
        File.WriteAllText(Path.Combine(dest, "x.txt"), "x");
        Assert.False(DataBackup.CreateAndVerify(_db, _prot, Data, dest).Ok);

        File.Move(Path.Combine(Data, "settings.json"), Path.Combine(Data, "settings.bak"));
        var r = DataBackup.CreateAndVerify(_db, _prot, Data, Path.Combine(_dir.Path, "b3"));
        Assert.False(r.Ok);
        Assert.Contains("settings.json", r.Error);
        File.Move(Path.Combine(Data, "settings.bak"), Path.Combine(Data, "settings.json"));
    }

    [Fact]
    public void Wrong_key_in_data_folder_makes_backup_unreadable_and_fails()
    {
        // key.dat u folderu podataka ne odgovara bazi (npr. pogrešno kopiran) → zapisi u kopiji nečitljivi → prekid
        var otherData = Path.Combine(_dir.Path, "drugi");
        Directory.CreateDirectory(otherData);
        DataProtector.LoadOrCreate(Path.Combine(otherData, "key.dat"));
        File.Copy(Path.Combine(Data, "settings.json"), Path.Combine(otherData, "settings.json"));
        var r = DataBackup.CreateAndVerify(_db, _prot, otherData, Path.Combine(_dir.Path, "b4"));
        Assert.False(r.Ok);
        Assert.Contains("nije čitljiv", r.Error);
    }

    [Fact]
    public void Prune_keeps_newest_backups()
    {
        var root = Path.Combine(_dir.Path, "prune");
        for (int i = 0; i < 5; i++)
        {
            var d = Directory.CreateDirectory(Path.Combine(root, $"pre-update-{i}"));
            d.CreationTimeUtc = DateTime.UtcNow.AddMinutes(i);
        }
        DataBackup.Prune(root, 3);
        Assert.Equal(new[] { "pre-update-2", "pre-update-3", "pre-update-4" }, Directory.GetDirectories(root).Select(Path.GetFileName).OrderBy(x => x));
    }

    [Fact]
    public void Redirect_probe_detects_package_cache_and_cleans_up()
    {
        // simulacija preusmeravanja: probni fajl se „pojavljuje“ u LocalCache paketa
        var fakeLocal = Path.Combine(_dir.Path, "Local");
        Directory.CreateDirectory(Path.Combine(fakeLocal, "Packages", "Neki.Paket_abc", "LocalCache", "Local"));
        Assert.Null(ProcessContext.RedirectingPackage(fakeLocal));
        Assert.Empty(Directory.GetFiles(fakeLocal, "nm-redirect-probe-*"));
    }
}
