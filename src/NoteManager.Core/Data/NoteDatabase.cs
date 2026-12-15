using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using NoteManager.Core.Config;
using NoteManager.Core.Models;
using NoteManager.Core.Parsing;

namespace NoteManager.Core.Data;

public sealed class StatsSnapshot
{
    public int Total { get; set; }
    public int Resolved { get; set; }
    public int CalledYes { get; set; }
    public int FieldIssued { get; set; }
    public Dictionary<string, int> ByStatus { get; set; } = new();
    public Dictionary<string, int> ByCategory { get; set; } = new();
}

/// <summary>
/// Lokalna SQLite baza. Svi poslovni podaci (polja unosa) čuvaju se šifrovani (AES-GCM);
/// u čitljivom obliku su samo interni identifikatori, vremena i kategorija/status/pozvan
/// (za filtere i zbirnu statistiku). Svi upiti su parametrizovani; upisi su u transakcijama.
/// Svi pozivi su serijalizovani (jedna konekcija, zaključavanje).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NoteDatabase : IDisposable
{
    public const int SchemaVersion = 1;
    public const int MaxClosedTabs = 25;
    public const string ResolvedStatus = "Resen";
    public const string CalledYes = "Da";
    public const string FieldIssuedStatus = "Izdat teren";

    private readonly SqliteConnection _conn;
    private readonly DataProtector _protector;
    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;

    public NoteDatabase(string dbPath, DataProtector protector, Func<DateTimeOffset>? clock = null)
    {
        _protector = protector;
        _clock = clock ?? (() => DateTimeOffset.Now);
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        _conn = new SqliteConnection(cs);
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("PRAGMA synchronous=FULL;");
        Exec("PRAGMA secure_delete=ON;");
        Exec("PRAGMA busy_timeout=5000;");
        Migrate();
    }

    private long Now => _clock().ToUnixTimeMilliseconds();

    private void Exec(string sql, SqliteTransaction? tx = null, params (string, object?)[] ps)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private SqliteCommand Cmd(string sql, SqliteTransaction? tx = null, params (string, object?)[] ps)
    {
        var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    private void Migrate()
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            Exec("""
                CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS tabs (tab_id TEXT PRIMARY KEY, position INTEGER NOT NULL, data BLOB NOT NULL);
                CREATE TABLE IF NOT EXISTS closed_tabs (id INTEGER PRIMARY KEY AUTOINCREMENT, closed_at INTEGER NOT NULL, data BLOB NOT NULL);
                CREATE TABLE IF NOT EXISTS history (
                    entry_id TEXT PRIMARY KEY, created_at INTEGER NOT NULL, updated_at INTEGER NOT NULL,
                    inc_hash TEXT, category TEXT NOT NULL DEFAULT '', status TEXT NOT NULL DEFAULT '',
                    called TEXT NOT NULL DEFAULT '', data BLOB NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_history_inc ON history(inc_hash);
                CREATE INDEX IF NOT EXISTS ix_history_updated ON history(updated_at);
                CREATE TABLE IF NOT EXISTS stats (
                    entry_id TEXT PRIMARY KEY, counted_at INTEGER NOT NULL, updated_at INTEGER NOT NULL,
                    category TEXT NOT NULL DEFAULT '', status TEXT NOT NULL DEFAULT '', called TEXT NOT NULL DEFAULT '');
                CREATE INDEX IF NOT EXISTS ix_stats_counted ON stats(counted_at);
                """, tx);
            Exec("INSERT OR IGNORE INTO meta(key, value) VALUES ('schema_version', $v);", tx, ("$v", SchemaVersion.ToString()));
            Exec("INSERT OR IGNORE INTO meta(key, value) VALUES ('stats_reset_at', '0');", tx);
            tx.Commit();
        }
    }

    private string? GetMeta(string key, SqliteTransaction? tx = null)
    {
        using var cmd = Cmd("SELECT value FROM meta WHERE key=$k;", tx, ("$k", key));
        return cmd.ExecuteScalar() as string;
    }

    private void SetMeta(string key, string value, SqliteTransaction? tx = null) =>
        Exec("INSERT INTO meta(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value;", tx, ("$k", key), ("$v", value));

    private byte[] Protect<T>(T obj) => _protector.Encrypt(JsonSerializer.Serialize(obj, Json.Compact));
    private T Unprotect<T>(byte[] blob) => JsonSerializer.Deserialize<T>(_protector.Decrypt(blob), Json.Compact)!;

    // ------------------------------------------------------------------ sesija (otvoreni tabovi)

    public void SaveSession(IReadOnlyList<TabState> tabs, string? activeTabId)
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            Exec("DELETE FROM tabs;", tx);
            for (int i = 0; i < tabs.Count; i++)
                Exec("INSERT INTO tabs(tab_id, position, data) VALUES ($id, $p, $d);", tx,
                    ("$id", tabs[i].TabId), ("$p", i), ("$d", Protect(tabs[i])));
            SetMeta("active_tab", activeTabId ?? "", tx);
            tx.Commit();
        }
    }

    public (List<TabState> Tabs, string? ActiveTabId, int Failed) LoadSession()
    {
        lock (_lock)
        {
            var list = new List<TabState>();
            int failed = 0;
            using (var cmd = Cmd("SELECT data FROM tabs ORDER BY position;"))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    try { list.Add(Unprotect<TabState>((byte[])r[0])); } catch { failed++; }
                }
            return (list, GetMeta("active_tab"), failed);
        }
    }

    // ------------------------------------------------------------------ zatvoreni tabovi

    public void PushClosedTab(TabState tab)
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            Exec("INSERT INTO closed_tabs(closed_at, data) VALUES ($t, $d);", tx, ("$t", Now), ("$d", Protect(tab)));
            Exec("DELETE FROM closed_tabs WHERE id NOT IN (SELECT id FROM closed_tabs ORDER BY id DESC LIMIT $n);", tx, ("$n", MaxClosedTabs));
            tx.Commit();
        }
    }

    public TabState? PopClosedTab()
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            long id; byte[] data;
            using (var cmd = Cmd("SELECT id, data FROM closed_tabs ORDER BY id DESC LIMIT 1;", tx))
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return null;
                id = r.GetInt64(0); data = (byte[])r[1];
            }
            Exec("DELETE FROM closed_tabs WHERE id=$id;", tx, ("$id", id));
            tx.Commit();
            try { return Unprotect<TabState>(data); } catch { return null; }
        }
    }

    public int ClosedTabCount()
    {
        lock (_lock)
        {
            using var cmd = Cmd("SELECT COUNT(*) FROM closed_tabs;");
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    // ------------------------------------------------------------------ istorija

    /// <summary>Upis ili ažuriranje unosa u istoriji (ključ je interni identifikator, ne INC). Vraća true ako je zapis nov.</summary>
    public bool UpsertHistory(string entryId, NoteFields fields, IReadOnlyDictionary<string, string> copiedHashes)
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            var now = Now;
            var key = IncValidator.DuplicateKey(fields.Inc);
            var incHash = key == null ? null : _protector.IndexHash(key);
            var payload = Protect(new HistoryPayload { Fields = fields, CopiedHashes = new(copiedHashes) });
            bool exists;
            using (var c = Cmd("SELECT 1 FROM history WHERE entry_id=$id;", tx, ("$id", entryId))) exists = c.ExecuteScalar() != null;
            if (exists)
                Exec("UPDATE history SET updated_at=$u, inc_hash=$h, category=$c, status=$s, called=$p, data=$d WHERE entry_id=$id;", tx,
                    ("$u", now), ("$h", incHash), ("$c", fields.Category ?? ""), ("$s", fields.Status ?? ""), ("$p", fields.Called ?? ""), ("$d", payload), ("$id", entryId));
            else
                Exec("INSERT INTO history(entry_id, created_at, updated_at, inc_hash, category, status, called, data) VALUES ($id, $u, $u, $h, $c, $s, $p, $d);", tx,
                    ("$id", entryId), ("$u", now), ("$h", incHash), ("$c", fields.Category ?? ""), ("$s", fields.Status ?? ""), ("$p", fields.Called ?? ""), ("$d", payload));
            tx.Commit();
            return !exists;
        }
    }

    private sealed class HistoryPayload
    {
        public NoteFields Fields { get; set; } = new();
        public Dictionary<string, string> CopiedHashes { get; set; } = new();
    }

    public List<HistoryEntry> GetHistory()
    {
        lock (_lock)
        {
            var list = new List<HistoryEntry>();
            using var cmd = Cmd("SELECT entry_id, created_at, updated_at, data FROM history ORDER BY updated_at DESC;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                try
                {
                    var p = Unprotect<HistoryPayload>((byte[])r[3]);
                    list.Add(new HistoryEntry
                    {
                        EntryId = r.GetString(0),
                        CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)).ToLocalTime(),
                        UpdatedAt = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2)).ToLocalTime(),
                        Fields = p.Fields ?? new(),
                        CopiedHashes = p.CopiedHashes ?? new(),
                    });
                }
                catch { /* oštećen zapis se preskače */ }
            }
            return list;
        }
    }

    public HistoryEntry? GetHistoryEntry(string entryId) => GetHistory().FirstOrDefault(h => h.EntryId == entryId);

    public bool HistoryExists(string entryId)
    {
        lock (_lock)
        {
            using var c = Cmd("SELECT 1 FROM history WHERE entry_id=$id;", null, ("$id", entryId));
            return c.ExecuteScalar() != null;
        }
    }

    /// <summary>Identifikatori unosa u istoriji sa istim normalizovanim INC brojem. Prazan INC se ne poredi.</summary>
    public List<string> FindHistoryByInc(string? inc, string? excludeEntryId = null)
    {
        var key = IncValidator.DuplicateKey(inc);
        if (key == null) return new();
        lock (_lock)
        {
            var list = new List<string>();
            using var cmd = Cmd("SELECT entry_id FROM history WHERE inc_hash=$h AND entry_id<>$ex ORDER BY updated_at DESC;", null,
                ("$h", _protector.IndexHash(key)), ("$ex", excludeEntryId ?? ""));
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    public int DeleteHistory(IEnumerable<string> entryIds)
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            int n = 0;
            foreach (var id in entryIds)
            {
                using var c = Cmd("DELETE FROM history WHERE entry_id=$id;", tx, ("$id", id));
                n += c.ExecuteNonQuery();
            }
            tx.Commit();
            CheckpointLocked();
            return n;
        }
    }

    public int DeleteAllHistory()
    {
        lock (_lock)
        {
            using var c = Cmd("DELETE FROM history;");
            var n = c.ExecuteNonQuery();
            Exec("DELETE FROM closed_tabs;");
            CheckpointLocked();
            return n;
        }
    }

    public int HistoryCount()
    {
        lock (_lock)
        {
            using var c = Cmd("SELECT COUNT(*) FROM history;");
            return Convert.ToInt32(c.ExecuteScalar());
        }
    }

    /// <summary>
    /// Briše istoriju i zatvorene tabove starije od roka. Ne dira aktivne tabove, šablone,
    /// podešavanja ni zbirnu statistiku. retentionDays = 0 → automatsko brisanje isključeno
    /// (zatvoreni tabovi su i dalje ograničeni brojem).
    /// </summary>
    public int Cleanup(int retentionDays)
    {
        if (retentionDays <= 0) return 0;
        var cutoff = _clock().AddDays(-retentionDays).ToUnixTimeMilliseconds();
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            int n;
            using (var c = Cmd("DELETE FROM history WHERE updated_at < $c;", tx, ("$c", cutoff))) n = c.ExecuteNonQuery();
            int closed;
            using (var c = Cmd("DELETE FROM closed_tabs WHERE closed_at < $c;", tx, ("$c", cutoff))) closed = c.ExecuteNonQuery();
            // statistika: čuva se zbirno; redovi bez ličnih podataka stariji od 400 dana se uklanjaju
            Exec("DELETE FROM stats WHERE counted_at < $c;", tx, ("$c", _clock().AddDays(-400).ToUnixTimeMilliseconds()));
            tx.Commit();
            if (n + closed > 0) CheckpointLocked();
            return n;
        }
    }

    private void CheckpointLocked()
    {
        try { Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch { /* ne sme oboriti brisanje */ }
    }

    // ------------------------------------------------------------------ statistika

    /// <summary>Uračunava unos jednom (prvi glavni Copy). Vraća true ako je unos tek sada uračunat.</summary>
    public bool CountEntry(string entryId, NoteFields f)
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            bool exists;
            using (var q = Cmd("SELECT 1 FROM stats WHERE entry_id=$id;", tx, ("$id", entryId))) exists = q.ExecuteScalar() != null;
            if (exists)
                Exec("UPDATE stats SET updated_at=$t, category=$c, status=$s, called=$p WHERE entry_id=$id;", tx,
                    ("$id", entryId), ("$t", Now), ("$c", f.Category ?? ""), ("$s", f.Status ?? ""), ("$p", f.Called ?? ""));
            else
                Exec("INSERT INTO stats(entry_id, counted_at, updated_at, category, status, called) VALUES ($id, $t, $t, $c, $s, $p);", tx,
                    ("$id", entryId), ("$t", Now), ("$c", f.Category ?? ""), ("$s", f.Status ?? ""), ("$p", f.Called ?? ""));
            tx.Commit();
            return !exists;
        }
    }

    public bool IsCounted(string entryId)
    {
        lock (_lock)
        {
            using var q = Cmd("SELECT 1 FROM stats WHERE entry_id=$id;", null, ("$id", entryId));
            return q.ExecuteScalar() != null;
        }
    }

    /// <summary>Ažurira kategoriju/status/pozvan već uračunatog unosa (bez ponovnog brojanja).</summary>
    public void UpdateCountedEntry(string entryId, NoteFields f)
    {
        lock (_lock)
        {
            Exec("UPDATE stats SET category=$c, status=$s, called=$p WHERE entry_id=$id AND (category<>$c OR status<>$s OR called<>$p);", null,
                ("$c", f.Category ?? ""), ("$s", f.Status ?? ""), ("$p", f.Called ?? ""), ("$id", entryId));
        }
    }

    public DateTimeOffset StatsResetAt
    {
        get
        {
            lock (_lock)
            {
                var v = GetMeta("stats_reset_at");
                return DateTimeOffset.FromUnixTimeMilliseconds(long.TryParse(v, out var ms) ? ms : 0).ToLocalTime();
            }
        }
    }

    /// <summary>Ručni reset brojača (početak smene). Ne briše statistiku, samo pomera početak perioda.</summary>
    public void ResetCounter()
    {
        lock (_lock) { SetMeta("stats_reset_at", (Now + 1).ToString()); }
    }

    public int ProcessedSinceReset()
    {
        lock (_lock)
        {
            var since = long.TryParse(GetMeta("stats_reset_at"), out var ms) ? ms : 0;
            using var c = Cmd("SELECT COUNT(*) FROM stats WHERE counted_at >= $s;", null, ("$s", since));
            return Convert.ToInt32(c.ExecuteScalar());
        }
    }

    public StatsSnapshot GetStats(DateTimeOffset since)
    {
        lock (_lock)
        {
            var s = new StatsSnapshot();
            using var cmd = Cmd("SELECT category, status, called FROM stats WHERE counted_at >= $s;", null, ("$s", since.ToUnixTimeMilliseconds()));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var cat = r.GetString(0); var st = r.GetString(1); var called = r.GetString(2);
                s.Total++;
                if (st == ResolvedStatus) s.Resolved++;
                if (st == FieldIssuedStatus) s.FieldIssued++;
                if (called == CalledYes) s.CalledYes++;
                var stKey = st.Length == 0 ? "(bez statusa)" : st;
                var catKey = cat.Length == 0 ? "(bez kategorije)" : cat;
                s.ByStatus[stKey] = s.ByStatus.GetValueOrDefault(stKey) + 1;
                s.ByCategory[catKey] = s.ByCategory.GetValueOrDefault(catKey) + 1;
            }
            return s;
        }
    }

    public sealed record DbCounts(long Tabs, long History, long Stats, long ClosedTabs, long LastHistoryUpdate, long LastStatsUpdate);

    public DbCounts GetCounts()
    {
        lock (_lock) { return ReadCounts(_conn); }
    }

    private static DbCounts ReadCounts(SqliteConnection c)
    {
        long Q(string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        return new(Q("SELECT COUNT(*) FROM tabs"), Q("SELECT COUNT(*) FROM history"), Q("SELECT COUNT(*) FROM stats"),
            Q("SELECT COUNT(*) FROM closed_tabs"), Q("SELECT IFNULL(MAX(updated_at),0) FROM history"), Q("SELECT IFNULL(MAX(updated_at),0) FROM stats"));
    }

    public sealed record InspectResult(string Integrity, DbCounts Counts, int UnreadableTabs, int UnreadableHistory);

    /// <summary>
    /// Otvara bazu SAMO ZA ČITANJE (npr. rezervnu kopiju) i proverava integritet, broj zapisa i da li se svi
    /// šifrovani zapisi mogu dešifrovati datim ključem. Ništa ne upisuje.
    /// </summary>
    public static InspectResult InspectReadOnly(string dbPath, DataProtector protector)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        using var c = new SqliteConnection(cs);
        c.Open();
        string integrity;
        using (var cmd = c.CreateCommand()) { cmd.CommandText = "PRAGMA integrity_check;"; integrity = cmd.ExecuteScalar() as string ?? ""; }
        var counts = ReadCounts(c);
        int badTabs = 0, badHist = 0;
        foreach (var (table, isTab) in new[] { ("tabs", true), ("history", false) })
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT data FROM {table};";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                try { protector.Decrypt((byte[])r[0]); }
                catch { if (isTab) badTabs++; else badHist++; }
            }
        }
        return new(integrity, counts, badTabs, badHist);
    }

    /// <summary>Konzistentna kopija cele baze (VACUUM INTO) — npr. pre ažuriranja aplikacije. Podaci ostaju šifrovani.</summary>
    public void BackupTo(string path)
    {
        lock (_lock)
        {
            if (File.Exists(path)) File.Delete(path);
            Exec("VACUUM INTO $p;", null, ("$p", path));
        }
    }

    public string GetIntegrity()
    {
        lock (_lock)
        {
            using var c = Cmd("PRAGMA quick_check;");
            return c.ExecuteScalar() as string ?? "";
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch { }
            _conn.Dispose();
        }
    }
}
