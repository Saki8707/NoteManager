using System.Text;
using NoteManager.Core.Config;
using NoteManager.Core.Data;
using NoteManager.Core.Formatting;
using NoteManager.Core.Models;
using NoteManager.Core.Services;

namespace NoteManager.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nmtest-" + Guid.NewGuid().ToString("N"));
    public TempDir() { Directory.CreateDirectory(Path); }
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, true); } catch { }
    }
}

public class DataTests : IDisposable
{
    private readonly TempDir _dir = new();
    private DateTimeOffset _now = new(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(1));
    private NoteDatabase _db;
    private readonly DataProtector _prot;

    public DataTests()
    {
        _prot = DataProtector.LoadOrCreate(Path.Combine(_dir.Path, "key.dat"));
        _db = new NoteDatabase(Path.Combine(_dir.Path, "db.sqlite"), _prot, () => _now);
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    private static TabState Tab(string user = "petar.petrovic", string inc = "INC000012345692", string status = "Resen") => new()
    {
        Fields = new NoteFields { User = user, Inc = inc, Status = status, Category = "NET", Called = "Da", KayakoNote = "TAJNA NAPOMENA" }
    };

    [Fact]
    public void Session_roundtrip_preserves_order_active_and_fields()
    {
        var a = Tab("a.a"); var b = Tab("b.b"); var c = Tab("c.c");
        _db.SaveSession(new[] { c, a, b }, a.TabId);
        _db.Dispose();
        _db = new NoteDatabase(Path.Combine(_dir.Path, "db.sqlite"), DataProtector.LoadOrCreate(Path.Combine(_dir.Path, "key.dat")), () => _now);
        var (tabs, active, failed) = _db.LoadSession();
        Assert.Equal(0, failed);
        Assert.Equal(new[] { "c.c", "a.a", "b.b" }, tabs.Select(t => t.Fields.User));
        Assert.Equal(a.TabId, active);
    }

    [Fact]
    public void Sensitive_data_is_not_stored_in_plaintext()
    {
        var t = Tab();
        _db.SaveSession(new[] { t }, t.TabId);
        new CopyRecorder(_db).RecordSuccess(t, CopyKind.Crm, "x");
        _db.Dispose();
        foreach (var f in Directory.GetFiles(_dir.Path, "db.sqlite*"))
        {
            var bytes = File.ReadAllBytes(f);
            var text = Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain("TAJNA NAPOMENA", text);
            Assert.DoesNotContain("petar.petrovic", text);
            Assert.DoesNotContain("INC000012345692", text);
        }
        _db = new NoteDatabase(Path.Combine(_dir.Path, "db.sqlite"), _prot, () => _now);
    }

    [Fact]
    public void First_copy_creates_history_and_counts_once()
    {
        var rec = new CopyRecorder(_db);
        var t = Tab();
        var r1 = rec.RecordSuccess(t, CopyKind.Crm, "o1");
        var r2 = rec.RecordSuccess(t, CopyKind.Kayako, "o2");
        var r3 = rec.RecordSuccess(t, CopyKind.Excel, "o3");
        var r4 = rec.RecordSuccess(t, CopyKind.Crm, "o1");
        Assert.True(r1.NewlyCounted && r1.NewHistoryRecord);
        Assert.False(r2.NewlyCounted || r3.NewlyCounted || r4.NewlyCounted);
        Assert.Equal(1, _db.HistoryCount());
        Assert.Equal(1, _db.ProcessedSinceReset());
    }

    [Fact]
    public void Two_entries_with_same_inc_are_separate_history_records()
    {
        var rec = new CopyRecorder(_db);
        rec.RecordSuccess(Tab(), CopyKind.Crm, "a");
        rec.RecordSuccess(Tab(), CopyKind.Crm, "a");
        Assert.Equal(2, _db.HistoryCount());
        Assert.Equal(2, _db.FindHistoryByInc(" inc000012345692").Count);
        Assert.Empty(_db.FindHistoryByInc(""));
    }

    [Fact]
    public void Changing_status_updates_counted_entry_without_double_count()
    {
        var rec = new CopyRecorder(_db);
        var t = Tab(status: "Pozvati");
        rec.RecordSuccess(t, CopyKind.Crm, "a");
        t.Fields.Status = "Izdat teren";
        _db.UpdateCountedEntry(t.EntryId, t.Fields);
        var s = _db.GetStats(DateTimeOffset.MinValue);
        Assert.Equal(1, s.Total);
        Assert.Equal(1, s.FieldIssued);
        Assert.DoesNotContain("Pozvati", s.ByStatus.Keys);
        Assert.Equal(1, s.CalledYes);
    }

    [Fact]
    public void Reset_counter_does_not_double_count_reopened_entry()
    {
        var rec = new CopyRecorder(_db);
        var t = Tab();
        rec.RecordSuccess(t, CopyKind.Crm, "a");
        _now = _now.AddMinutes(1);
        _db.ResetCounter();
        Assert.Equal(0, _db.ProcessedSinceReset());
        _now = _now.AddMinutes(1);
        rec.RecordSuccess(t, CopyKind.Excel, "b"); // isti unos ponovo kopiran posle reseta
        Assert.Equal(0, _db.ProcessedSinceReset());
        rec.RecordSuccess(Tab("novi.user"), CopyKind.Crm, "c");
        Assert.Equal(1, _db.ProcessedSinceReset());
        Assert.Equal(2, _db.GetStats(DateTimeOffset.MinValue).Total);
    }

    [Fact]
    public void Retention_24h_and_change_of_retention()
    {
        var rec = new CopyRecorder(_db);
        rec.RecordSuccess(Tab("stari.user"), CopyKind.Crm, "a");
        _now = _now.AddHours(25);
        rec.RecordSuccess(Tab("novi.user"), CopyKind.Crm, "b");
        Assert.Equal(0, _db.Cleanup(0)); // isključeno
        Assert.Equal(2, _db.HistoryCount());
        Assert.Equal(1, _db.Cleanup(1));
        Assert.Equal(new[] { "novi.user" }, _db.GetHistory().Select(h => h.Fields.User));
        // zbirna statistika ostaje
        Assert.Equal(2, _db.GetStats(DateTimeOffset.MinValue).Total);
        _now = _now.AddDays(2);
        Assert.Equal(0, _db.Cleanup(3));
        Assert.Equal(1, _db.Cleanup(1));
    }

    [Fact]
    public void Update_refreshes_retention_timer()
    {
        var rec = new CopyRecorder(_db);
        var t = Tab();
        rec.RecordSuccess(t, CopyKind.Crm, "a");
        _now = _now.AddHours(20);
        rec.RecordSuccess(t, CopyKind.Kayako, "b");
        _now = _now.AddHours(10);
        Assert.Equal(0, _db.Cleanup(1));
    }

    [Fact]
    public void Closed_tabs_are_subject_to_retention()
    {
        _db.PushClosedTab(Tab());
        _now = _now.AddDays(2);
        _db.Cleanup(1);
        Assert.Null(_db.PopClosedTab());
    }

    [Fact]
    public void Closed_tab_stack_is_lifo()
    {
        _db.PushClosedTab(Tab("prvi.a"));
        _db.PushClosedTab(Tab("drugi.b"));
        Assert.Equal("drugi.b", _db.PopClosedTab()!.Fields.User);
        Assert.Equal("prvi.a", _db.PopClosedTab()!.Fields.User);
        Assert.Null(_db.PopClosedTab());
    }

    [Fact]
    public void Delete_history_single_and_all()
    {
        var rec = new CopyRecorder(_db);
        var a = Tab(); var b = Tab();
        rec.RecordSuccess(a, CopyKind.Crm, "x");
        rec.RecordSuccess(b, CopyKind.Crm, "x");
        Assert.Equal(1, _db.DeleteHistory(new[] { a.EntryId }));
        Assert.Equal(1, _db.HistoryCount());
        _db.DeleteAllHistory();
        Assert.Equal(0, _db.HistoryCount());
        Assert.Equal(2, _db.GetStats(DateTimeOffset.MinValue).Total);
    }

    [Fact]
    public void Wrong_key_cannot_read_data()
    {
        var t = Tab();
        _db.SaveSession(new[] { t }, t.TabId);
        _db.Dispose();
        File.Delete(Path.Combine(_dir.Path, "key.dat"));
        _db = new NoteDatabase(Path.Combine(_dir.Path, "db.sqlite"), DataProtector.LoadOrCreate(Path.Combine(_dir.Path, "key.dat")), () => _now);
        var (tabs, _, failed) = _db.LoadSession();
        Assert.Empty(tabs);
        Assert.Equal(1, failed);
    }
}

public class EntryLogicTests
{
    private readonly CopyFormats _f = new();

    private static TabState Filled() => new()
    {
        Fields = new NoteFields { User = "u.u", Inc = "INC000000000001", Category = "NET", Problem = "p", KayakoNote = "k" }
    };

    private static void MarkCopied(TabState t, CopyKind k, CopyFormats f) =>
        t.CopiedHashes[CopyFormats.Key(k)] = FormatEngine.Hash(f.Render(k, t.Fields));

    [Fact]
    public void Indicators_depend_on_actual_output()
    {
        var t = Filled();
        foreach (var k in CopyKindNames.All) MarkCopied(t, k, _f);
        Assert.True(EntryLogic.AllIndicatorsOn(t, _f));

        t.Fields.Category = "TP"; // samo Excel
        Assert.True(EntryLogic.IndicatorOn(t, CopyKind.Crm, _f));
        Assert.True(EntryLogic.IndicatorOn(t, CopyKind.Kayako, _f));
        Assert.False(EntryLogic.IndicatorOn(t, CopyKind.Excel, _f));

        foreach (var k in CopyKindNames.All) MarkCopied(t, k, _f);
        t.Fields.Problem = "drugo"; // samo Kayako
        Assert.True(EntryLogic.IndicatorOn(t, CopyKind.Crm, _f));
        Assert.False(EntryLogic.IndicatorOn(t, CopyKind.Kayako, _f));
        Assert.True(EntryLogic.IndicatorOn(t, CopyKind.Excel, _f));

        foreach (var k in CopyKindNames.All) MarkCopied(t, k, _f);
        t.Fields.Inc = "INC000000000002"; // CRM i Excel
        Assert.False(EntryLogic.IndicatorOn(t, CopyKind.Crm, _f));
        Assert.True(EntryLogic.IndicatorOn(t, CopyKind.Kayako, _f));
        Assert.False(EntryLogic.IndicatorOn(t, CopyKind.Excel, _f));

        foreach (var k in CopyKindNames.All) MarkCopied(t, k, _f);
        t.Fields.User = "x.y"; // sva tri
        Assert.DoesNotContain(CopyKindNames.All, k => EntryLogic.IndicatorOn(t, k, _f));

        foreach (var k in CopyKindNames.All) MarkCopied(t, k, _f);
        t.Fields.Paste = "nesto"; // polje za lepljenje ne utiče
        Assert.True(EntryLogic.AllIndicatorsOn(t, _f));
    }

    [Fact]
    public void Clear_and_undo()
    {
        var t = Filled();
        MarkCopied(t, CopyKind.Crm, _f);
        t.Counted = true;
        var oldId = t.EntryId;
        EntryLogic.Clear(t, DateTimeOffset.Now);
        Assert.False(t.Fields.HasAnyInput);
        Assert.NotEqual(oldId, t.EntryId);
        Assert.Empty(t.CopiedHashes);
        Assert.False(t.Counted);
        Assert.False(EntryLogic.UndoNeedsConfirmation(t));
        Assert.True(EntryLogic.UndoClear(t, DateTimeOffset.Now));
        Assert.Equal(oldId, t.EntryId);
        Assert.Equal("u.u", t.Fields.User);
        Assert.True(t.Counted);
        Assert.True(EntryLogic.IndicatorOn(t, CopyKind.Crm, _f));
    }

    [Fact]
    public void Undo_needs_confirmation_after_new_input()
    {
        var t = Filled();
        EntryLogic.Clear(t, DateTimeOffset.Now);
        t.Fields.User = "novi";
        Assert.True(EntryLogic.UndoNeedsConfirmation(t));
    }

    [Fact]
    public void Undo_expires_with_retention()
    {
        var t = Filled();
        var now = DateTimeOffset.Now;
        EntryLogic.Clear(t, now.AddDays(-2));
        Assert.False(EntryLogic.PurgeExpiredUndo(t, 0, now));
        Assert.True(EntryLogic.PurgeExpiredUndo(t, 1, now));
        Assert.Null(t.Undo);
    }

    [Fact]
    public void Tabs_are_isolated()
    {
        var a = Filled();
        var b = a.Duplicate();
        Assert.NotEqual(a.EntryId, b.EntryId);
        Assert.NotEqual(a.TabId, b.TabId);
        b.Fields.User = "drugi";
        Assert.Equal("u.u", a.Fields.User);
        EntryLogic.Clear(b, DateTimeOffset.Now);
        Assert.Equal("u.u", a.Fields.User);
    }

    [Fact]
    public void Auto_new_tab_rules()
    {
        var g = new GeneralSettings { AutoNewTab = AutoNewTabMode.Off };
        var t = Filled();
        foreach (var k in CopyKindNames.All) MarkCopied(t, k, _f);
        Assert.False(EntryLogic.ShouldOpenAutoNewTab(t, CopyKind.Excel, g, _f));

        g.AutoNewTab = AutoNewTabMode.AfterAllThree;
        Assert.True(EntryLogic.ShouldOpenAutoNewTab(t, CopyKind.Excel, g, _f));
        t.AutoNewTabDone = true;
        Assert.False(EntryLogic.ShouldOpenAutoNewTab(t, CopyKind.Excel, g, _f));

        var t2 = Filled();
        MarkCopied(t2, CopyKind.Crm, _f);
        Assert.False(EntryLogic.ShouldOpenAutoNewTab(t2, CopyKind.Crm, g, _f));
        g.AutoNewTab = AutoNewTabMode.AfterSelected; g.AutoNewTabAfterCrm = true; g.AutoNewTabAfterExcel = false;
        Assert.True(EntryLogic.ShouldOpenAutoNewTab(t2, CopyKind.Crm, g, _f));
        Assert.False(EntryLogic.ShouldOpenAutoNewTab(t2, CopyKind.Excel, g, _f));
    }

    [Fact]
    public void Tab_title_rules()
    {
        var t = new TabState();
        Assert.Equal("Novi unos", t.AutoTitle);
        t.Fields.Inc = "INC1";
        Assert.Equal("INC1", t.AutoTitle);
        t.Fields.User = "u.u";
        Assert.Equal("u.u", t.AutoTitle);
        t.CustomTitle = "Moj";
        Assert.Equal("Moj", t.AutoTitle);
    }
}

public class ConfigTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Export_contains_no_business_data_and_roundtrips()
    {
        var s = new AppSettings();
        s.Window.X = 123;
        var json = ConfigTransfer.Export(s);
        Assert.DoesNotContain("\"window\"", json);
        Assert.DoesNotContain("\"x\": 123", json);
        Assert.DoesNotContain("\"history\"", json);
        Assert.DoesNotContain("\"tabs\"", json);
        var r = ConfigTransfer.Parse(json, new AppSettings());
        Assert.Empty(r.Errors);
        Assert.NotNull(r.Settings);
        Assert.Equal(FormatEngine.DefaultCrm, r.Settings!.Formats.Crm);
        Assert.Equal(11, r.Settings.Menus.Categories.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"format\":\"X\",\"schemaVersion\":1}")]
    [InlineData("{\"format\":\"NoteManager.Config\",\"schemaVersion\":99,\"settings\":{}}")]
    [InlineData("{\"format\":\"NoteManager.Config\",\"schemaVersion\":1,\"settings\":{\"unknown\":1}}")]
    public void Import_rejects_invalid(string json)
    {
        var r = ConfigTransfer.Parse(json, new AppSettings());
        Assert.NotEmpty(r.Errors);
        Assert.Null(r.Settings);
    }

    [Fact]
    public void Import_rejects_duplicate_menu_options_and_bad_colors()
    {
        var s = new AppSettings();
        s.Menus.Categories.Add("net");
        s.Menus.StatusColors["Resen"] = "zeleno";
        var r = ConfigTransfer.Parse(ConfigTransfer.Export(s), new AppSettings());
        Assert.Null(r.Settings);
        Assert.Contains(r.Errors, e => e.Contains("ponavlja"));
        Assert.Contains(r.Errors, e => e.Contains("#RRGGBB"));
    }

    [Fact]
    public void Settings_store_atomic_and_corrupt_recovery()
    {
        var path = Path.Combine(_dir.Path, "settings.json");
        var store = new SettingsStore(path);
        var s = new AppSettings();
        s.Storage.RetentionDays = 7;
        store.Save(s);
        Assert.Equal(7, store.Load(out var w).Storage.RetentionDays);
        Assert.Null(w);
        File.WriteAllText(path, "{ oštećeno");
        var loaded = store.Load(out w);
        Assert.NotNull(w);
        Assert.Equal(1, loaded.Storage.RetentionDays);
        Assert.Single(Directory.GetFiles(_dir.Path, "settings.json.corrupt-*"));
    }

    [Fact]
    public void Defaults_match_spec()
    {
        var s = new AppSettings();
        Assert.Equal(new[] { "HD", "TP", "NET", "IPTV", "VOIP", "NET+IPTV", "NET+VOIP", "IPTV+VOIP", "NZT", "Telekom", "Korisnik" }, s.Menus.Categories);
        Assert.Equal(new[] { "Resen", "In progress", "Pozvati", "Druga smena", "Izdat teren", "PRESEK" }, s.Menus.Statuses);
        Assert.Equal(new[] { "Da" }, s.Menus.Called);
        Assert.Equal(1, s.Storage.RetentionDays);
        Assert.Equal(AutoNewTabMode.Off, s.General.AutoNewTab);
        Assert.False(s.General.StartWithWindows);
        Assert.Equal(2, s.Notifications.CopyToastSeconds);
    }
}
