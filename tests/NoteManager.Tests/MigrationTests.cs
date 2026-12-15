using Microsoft.Win32;
using NoteManager.Core.Config;
using NoteManager.Core.Data;
using NoteManager.Core.Install;
using NoteManager.Core.Models;

namespace NoteManager.Tests;

/// <summary>
/// Prelazak sa stare instalacije (Install.cmd) na Velopack. Sve se radi u privremenim folderima i
/// privremenom registry ključu — prava instalacija i podaci se ne diraju.
/// </summary>
public class MigrationTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _regParent = @"Software\NoteManagerTests\" + Guid.NewGuid().ToString("N") + @"\Uninstall";
    private string Legacy => Path.Combine(_dir.Path, "Programs", "NoteManager");
    private string Data => Path.Combine(_dir.Path, "NoteManager");
    private string Desktop => Path.Combine(_dir.Path, "Desktop");
    private string StartMenu => Path.Combine(_dir.Path, "StartMenu");

    public void Dispose()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\NoteManagerTests", false); } catch { }
        _dir.Dispose();
    }

    private void CreateLegacyInstall()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "Assets"));
        File.WriteAllText(Path.Combine(Legacy, "NoteManager.exe"), "stari program");
        File.WriteAllText(Path.Combine(Legacy, "Uninstall.ps1"), "#");
        using var k = Registry.CurrentUser.CreateSubKey(_regParent + @"\NoteManager");
        k.SetValue("DisplayName", "Note Manager");
        k.SetValue("InstallLocation", Legacy);
    }

    /// <summary>Pravi podatke u „starom“ formatu: baza sa tabovima, istorijom i statistikom, settings.json bez sekcije „updates“.</summary>
    private (string TabId, string EntryId) CreateUserData()
    {
        Directory.CreateDirectory(Data);
        var prot = DataProtector.LoadOrCreate(Path.Combine(Data, "key.dat"));
        var tab = new TabState { Fields = new NoteFields { User = "petar.petrovic", Inc = "INC000012345692", Status = "Resen", KayakoNote = "napomena" } };
        using (var db = new NoteDatabase(Path.Combine(Data, "notemanager.db"), prot))
        {
            db.SaveSession(new[] { tab }, tab.TabId);
            new Core.Services.CopyRecorder(db).RecordSuccess(tab, CopyKind.Crm, "x");
        }
        var s = new AppSettings();
        s.Templates.Add(new NoteTemplate { Name = "Moj šablon", Text = "tekst" });
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(s, Json.Options))!.AsObject();
        json.Remove("updates"); // stara verzija nije imala ovu sekciju
        File.WriteAllText(Path.Combine(Data, "settings.json"), json.ToJsonString());
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return (tab.TabId, tab.EntryId);
    }

    private static Dictionary<string, string> Snapshot(string dir) =>
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(dir, f), f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));

    private static void MakeShortcut(string lnk, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        var t = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic shell = Activator.CreateInstance(t)!;
        dynamic sc = shell.CreateShortcut(lnk);
        sc.TargetPath = target;
        sc.Save();
    }

    private LegacyInstallMigration Migration(Func<string, bool>? running = null, string? currentExeDir = null) => new()
    {
        LegacyDir = Legacy,
        DataDir = Data,
        ShortcutPaths = new[] { Path.Combine(StartMenu, "Note Manager.lnk"), Path.Combine(Desktop, "Note Manager.lnk") },
        UninstallParentKey = _regParent,
        CurrentExeDir = currentExeDir ?? Path.Combine(_dir.Path, "NoteManagerApp", "current"),
        IsRunning = running ?? (_ => false),
    };

    [Fact]
    public void Removes_legacy_program_entry_and_its_shortcuts_but_keeps_all_user_data()
    {
        CreateLegacyInstall();
        var (tabId, entryId) = CreateUserData();
        MakeShortcut(Path.Combine(StartMenu, "Note Manager.lnk"), Path.Combine(Legacy, "NoteManager.exe"));
        MakeShortcut(Path.Combine(Desktop, "Note Manager.lnk"), Path.Combine(Legacy, "NoteManager.exe"));
        var before = Snapshot(Data);

        var r = Migration().Run();

        Assert.False(r.Skipped);
        Assert.True(r.RemovedDir);
        Assert.True(r.RemovedUninstallKey);
        Assert.Equal(2, r.RemovedShortcuts.Count);
        Assert.False(Directory.Exists(Legacy));
        using (var k = Registry.CurrentUser.OpenSubKey(_regParent + @"\NoteManager")) Assert.Null(k);
        // podaci: identični bajt po bajt
        Assert.Equal(before, Snapshot(Data));
    }

    [Fact]
    public void Removes_leftover_uninstall_entry_when_folder_is_already_gone()
    {
        // stanje posle delimičnog prelaska: folder obrisan, unos u Aplikacijama ostao
        using (var k = Registry.CurrentUser.CreateSubKey(_regParent + @"\NoteManager"))
        {
            k.SetValue("DisplayName", "Note Manager");
            k.SetValue("DisplayVersion", "1.0.0");
            k.SetValue("InstallLocation", Legacy);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        }
        var m = Migration();
        Assert.False(Directory.Exists(Legacy));
        Assert.True(m.HasLegacyLeftovers());
        var r = m.Run();
        Assert.Null(r.RegistryError);
        Assert.True(r.RemovedUninstallKey);
        Assert.False(m.HasLegacyLeftovers());
        using var after = Registry.CurrentUser.OpenSubKey(_regParent + @"\NoteManager");
        Assert.Null(after);
    }

    [Fact]
    public void Detailed_log_describes_every_step_without_paths()
    {
        CreateLegacyInstall();
        MakeShortcut(Path.Combine(Desktop, "Note Manager.lnk"), Path.Combine(Legacy, "NoteManager.exe"));
        var m = Migration();
        var (found, details) = m.CheckLeftovers();
        Assert.True(found);
        Assert.Contains("program=True", details);
        Assert.Contains("keyMatched=True", details);
        var r = m.Run();
        var line = r.ForLog();
        Assert.Contains("folderFound=True folderRemoved=True", line);
        Assert.Contains("keyFound=True keyMatched=True keyRemoved=True", line);
        Assert.Contains("shortcutsChecked=1 shortcutsRemoved=1", line);
        Assert.Contains("regError=-", line);
        Assert.DoesNotContain(_dir.Path, line);
    }

    [Fact]
    public void No_leftovers_when_nothing_installed_or_entry_belongs_to_other_program()
    {
        Assert.False(Migration().HasLegacyLeftovers());
        using (var k = Registry.CurrentUser.CreateSubKey(_regParent + @"\NoteManager"))
            k.SetValue("InstallLocation", @"C:\Neki\Drugi\Program");
        Assert.False(Migration().HasLegacyLeftovers());
    }

    [Fact]
    public void Keeps_shortcuts_that_point_to_new_velopack_install()
    {
        CreateLegacyInstall();
        var newExe = Path.Combine(_dir.Path, "NoteManagerApp", "current", "NoteManager.exe");
        MakeShortcut(Path.Combine(Desktop, "Note Manager.lnk"), newExe);
        var r = Migration().Run();
        Assert.Empty(r.RemovedShortcuts);
        Assert.True(File.Exists(Path.Combine(Desktop, "Note Manager.lnk")));
    }

    [Fact]
    public void Does_nothing_while_old_version_is_running()
    {
        CreateLegacyInstall();
        MakeShortcut(Path.Combine(Desktop, "Note Manager.lnk"), Path.Combine(Legacy, "NoteManager.exe"));
        var r = Migration(running: _ => true).Run();
        Assert.True(r.Skipped);
        Assert.True(Directory.Exists(Legacy));
        Assert.True(File.Exists(Path.Combine(Desktop, "Note Manager.lnk")));
        using var k = Registry.CurrentUser.OpenSubKey(_regParent + @"\NoteManager");
        Assert.NotNull(k);
    }

    [Fact]
    public void Never_deletes_when_paths_overlap_with_data_or_current_program()
    {
        CreateLegacyInstall();
        var m1 = new LegacyInstallMigration { LegacyDir = Data, DataDir = Data, UninstallParentKey = _regParent };
        Assert.True(m1.Run().Skipped);
        var m2 = new LegacyInstallMigration { LegacyDir = _dir.Path, DataDir = Data, UninstallParentKey = _regParent };
        Assert.True(m2.Run().Skipped);
        Assert.True(Migration(currentExeDir: Legacy).Run().Skipped);
        Assert.True(Directory.Exists(Legacy));
    }

    [Fact]
    public void Does_not_delete_folder_without_program_or_foreign_uninstall_entry()
    {
        Directory.CreateDirectory(Legacy);
        File.WriteAllText(Path.Combine(Legacy, "nesto-drugo.txt"), "x");
        using (var k = Registry.CurrentUser.CreateSubKey(_regParent + @"\NoteManager"))
            k.SetValue("InstallLocation", @"C:\Neki\Drugi\Program");
        var r = Migration().Run();
        Assert.False(r.RemovedDir);
        Assert.False(r.RemovedUninstallKey);
        Assert.True(File.Exists(Path.Combine(Legacy, "nesto-drugo.txt")));
    }

    [Fact]
    public void New_version_reads_old_data_tabs_history_stats_and_settings()
    {
        var (tabId, entryId) = CreateUserData();
        var before = Snapshot(Data);

        // nova verzija učitava podešavanja bez sekcije "updates"
        var store = new SettingsStore(Path.Combine(Data, "settings.json"));
        var s = store.Load(out var warning);
        Assert.Null(warning);
        Assert.NotNull(s.Updates);
        Assert.True(s.Updates.AutoCheck);
        Assert.Contains(s.Templates, t => t.Name == "Moj šablon");

        // nova verzija otvara staru bazu istim ključem
        var prot = DataProtector.LoadOrCreate(Path.Combine(Data, "key.dat"));
        using (var db = new NoteDatabase(Path.Combine(Data, "notemanager.db"), prot))
        {
            var (tabs, active, failed) = db.LoadSession();
            Assert.Equal(0, failed);
            Assert.Equal(tabId, active);
            Assert.Equal("petar.petrovic", tabs.Single().Fields.User);
            Assert.Single(db.GetHistory(), h => h.EntryId == entryId);
            Assert.True(db.IsCounted(entryId));
            Assert.Equal("ok", db.GetIntegrity());

            // rezervna kopija pre ažuriranja: čitljiva i potpuna
            var backup = Path.Combine(_dir.Path, "backup", "notemanager.db");
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            db.BackupTo(backup);
            using var copy = new NoteDatabase(backup, prot);
            Assert.Equal("petar.petrovic", copy.LoadSession().Tabs.Single().Fields.User);
            Assert.Equal(1, copy.HistoryCount());
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        // učitavanje ne menja settings.json ni key.dat
        var after = Snapshot(Data);
        Assert.Equal(before["settings.json"], after["settings.json"]);
        Assert.Equal(before["key.dat"], after["key.dat"]);
    }
}
