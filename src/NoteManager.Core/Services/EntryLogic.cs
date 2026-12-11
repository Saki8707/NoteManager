using System.Runtime.Versioning;
using NoteManager.Core.Config;
using NoteManager.Core.Data;
using NoteManager.Core.Formatting;
using NoteManager.Core.Models;

namespace NoteManager.Core.Services;

/// <summary>Pravila za tab/unos koja ne zavise od korisničkog interfejsa (testabilna).</summary>
public static class EntryLogic
{
    /// <summary>
    /// Indikator je uključen samo ako je trenutni izlaz formata identičan poslednjem uspešno kopiranom.
    /// Tako se resetuje tačno kada se promeni stvarni izlaz tog formata (važi i za prilagođene formate).
    /// </summary>
    public static bool IndicatorOn(TabState tab, CopyKind kind, CopyFormats formats) =>
        tab.CopiedHashes.TryGetValue(CopyFormats.Key(kind), out var h) &&
        h == FormatEngine.Hash(formats.Render(kind, tab.Fields));

    public static bool AllIndicatorsOn(TabState tab, CopyFormats formats) =>
        CopyKindNames.All.All(k => IndicatorOn(tab, k, formats));

    /// <summary>Nedovršen unos: ima sadržaj, a nijedan trenutni izlaz nije kopiran.</summary>
    public static bool IsUnfinished(TabState tab, CopyFormats formats) =>
        tab.Fields.HasContent && !CopyKindNames.All.Any(k => IndicatorOn(tab, k, formats));

    /// <summary>Clear: briše polja i indikatore aktivnog taba; novi identifikator unosa; čuva stanje za Undo.</summary>
    public static void Clear(TabState tab, DateTimeOffset now)
    {
        tab.Undo = new UndoSnapshot
        {
            Fields = tab.Fields.Clone(),
            EntryId = tab.EntryId,
            Counted = tab.Counted,
            CustomTitle = tab.CustomTitle,
            CopiedHashes = new(tab.CopiedHashes),
            AutoNewTabDone = tab.AutoNewTabDone,
            TakenAt = now,
        };
        tab.Fields = new NoteFields();
        tab.EntryId = Guid.NewGuid().ToString("N");
        tab.Counted = false;
        tab.CustomTitle = null;
        tab.CopiedHashes.Clear();
        tab.AutoNewTabDone = false;
        tab.LastActivity = now;
    }

    /// <summary>Da li Undo Clear traži potvrdu (posle Clear-a je unet novi sadržaj).</summary>
    public static bool UndoNeedsConfirmation(TabState tab) => tab.Undo != null && tab.Fields.HasAnyInput;

    public static bool UndoClear(TabState tab, DateTimeOffset now)
    {
        var u = tab.Undo;
        if (u == null) return false;
        tab.Fields = u.Fields.Clone();
        tab.EntryId = u.EntryId;
        tab.Counted = u.Counted;
        tab.CustomTitle = u.CustomTitle;
        tab.CopiedHashes = new(u.CopiedHashes);
        tab.AutoNewTabDone = u.AutoNewTabDone;
        tab.Undo = null;
        tab.LastActivity = now;
        return true;
    }

    /// <summary>Undo podaci ne smeju zaobići rok čuvanja istorije.</summary>
    public static bool PurgeExpiredUndo(TabState tab, int retentionDays, DateTimeOffset now)
    {
        if (tab.Undo == null || retentionDays <= 0) return false;
        if (tab.Undo.TakenAt < now.AddDays(-retentionDays)) { tab.Undo = null; return true; }
        return false;
    }

    /// <summary>
    /// Da li posle uspešnog kopiranja treba otvoriti novi prazan tab. Otvara se najviše jednom po unosu.
    /// </summary>
    public static bool ShouldOpenAutoNewTab(TabState tab, CopyKind copied, GeneralSettings g, CopyFormats formats)
    {
        if (tab.AutoNewTabDone) return false;
        return g.AutoNewTab switch
        {
            AutoNewTabMode.AfterAllThree => AllIndicatorsOn(tab, formats),
            AutoNewTabMode.AfterSelected => copied switch
            {
                CopyKind.Crm => g.AutoNewTabAfterCrm,
                CopyKind.Kayako => g.AutoNewTabAfterKayako,
                CopyKind.Excel => g.AutoNewTabAfterExcel,
                _ => false
            },
            _ => false
        };
    }
}

/// <summary>Posledice uspešnog glavnog Copy-a: indikator, istorija, brojač.</summary>
[SupportedOSPlatform("windows")]
public sealed class CopyRecorder
{
    private readonly NoteDatabase _db;
    public CopyRecorder(NoteDatabase db) { _db = db; }

    public sealed record Result(bool NewlyCounted, bool NewHistoryRecord);

    /// <summary>
    /// Poziva se tek NAKON potvrđenog upisa u clipboard. Prvi glavni Copy upisuje unos u istoriju i
    /// uračunava ga; sledeći ažuriraju isti zapis (po internom identifikatoru), bez dupliranja.
    /// </summary>
    public Result RecordSuccess(TabState tab, CopyKind kind, string output)
    {
        tab.CopiedHashes[CopyFormats.Key(kind)] = FormatEngine.Hash(output);
        tab.LastActivity = DateTimeOffset.Now;
        bool newHistory = _db.UpsertHistory(tab.EntryId, tab.Fields, tab.CopiedHashes);
        bool counted = _db.CountEntry(tab.EntryId, tab.Fields);
        tab.Counted = true;
        return new Result(counted, newHistory);
    }
}
