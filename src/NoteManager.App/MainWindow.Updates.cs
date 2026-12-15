using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteManager.App.Interop;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Updates;

namespace NoteManager.App;

public sealed partial class MainWindow
{
    internal UpdateService Updates { get; } = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _updateTimer;
    private bool _updateNotified;

    /// <summary>Pokreće se posle otvaranja prozora: prvo provera posle 15 s, zatim na svakih 6 sati.</summary>
    private void StartUpdateChecks()
    {
        AppServices.UpdateLog.Write("startup", $"version={Updates.CurrentVersion} installed={Updates.IsInstalled} foreignPackage={Updates.BlockedByForeignPackage}");
        if (Updates.CanUpdate)
        {
            // prelazak sa stare instalacije (Install.cmd) — ponavlja se pri svakom pokretanju dok ne uspe
            _ = Task.Run(() => InstallHooks.RemoveLegacyInstall("startup"));
            // putanja programa se menja pri prelasku na Setup.exe → osveži automatsko pokretanje
            if (S.General.StartWithWindows)
                try { AutoStart.Apply(true, S.General.StartMinimized); } catch (Exception ex) { Log.Error("autostart", ex); }
        }
        _updateTimer = _dq.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromSeconds(15);
        _updateTimer.IsRepeating = false;
        _updateTimer.Tick += async (t, _) =>
        {
            t.Interval = TimeSpan.FromHours(6);
            t.Start();
            if (S.Updates.AutoCheck) await CheckForUpdatesAsync(silent: true);
        };
        _updateTimer.Start();
    }

    /// <summary>Provera ažuriranja. Tihi režim prikazuje samo obaveštenje kada postoji nova verzija.</summary>
    internal async Task<bool> CheckForUpdatesAsync(bool silent)
    {
        if (Updates.BlockedByForeignPackage)
        {
            if (!silent) ShowToast("Ažuriranje je isključeno: aplikacija je pokrenuta iz druge aplikacije.", error: true);
            return false;
        }
        if (!Updates.IsInstalled)
        {
            if (!silent) ShowToast("Ažuriranja rade samo za instalaciju preko Setup.exe.", error: true);
            return false;
        }
        var found = await Updates.CheckAsync();
        if (Updates.LastError != null)
        {
            if (!silent) ShowToast(Updates.LastError, error: true);
            return false;
        }
        if (!found)
        {
            if (!silent) ShowToast($"Imate najnoviju verziju ({Updates.CurrentVersion}).");
            return false;
        }
        var v = Updates.AvailableVersion!;
        if (!UpdateNotificationPolicy.ShouldNotify(silent, v, S.Updates.SkippedVersion, _updateNotified)) return true;
        _updateNotified = true;
        ShowMessage(InfoBarSeverity.Success, "Dostupna je nova verzija",
            $"Note Manager {v} je dostupan (trenutna verzija: {Updates.CurrentVersion}).",
            ("Ažuriraj sada", () => _ = UpdateNowAsync()),
            ("Šta je novo", () => _ = ShowReleaseNotesAsync()),
            ("Preskoči ovu verziju", () => { S.Updates.SkippedVersion = v; _ = Services.SaveSettingsAsync(); }));
        return true;
    }

    internal static string NotesToText(string? md)
    {
        if (string.IsNullOrWhiteSpace(md)) return "Za ovu verziju nisu navedene novosti.";
        var lines = md.Replace("\r\n", "\n").Split('\n').Select(l =>
        {
            var t = l.TrimEnd();
            while (t.StartsWith('#')) t = t[1..];
            t = t.Trim();
            if (t.StartsWith("- ") || t.StartsWith("* ")) t = "• " + t[2..];
            return t.Replace("**", "").Replace("`", "");
        });
        return string.Join("\n", lines).Trim();
    }

    internal async Task ShowReleaseNotesAsync()
    {
        if (Updates.AvailableVersion == null) return;
        await UiX.Info($"Novosti u verziji {Updates.AvailableVersion}", NotesToText(Updates.AvailableNotes));
    }

    /// <summary>Posle potvrde: preuzimanje, provera potpisa, čuvanje, rezervna kopija sa proverom, ponovno pokretanje.</summary>
    internal async Task UpdateNowAsync()
    {
        if (Updates.Available == null || Updates.Busy) return;
        var v = Updates.AvailableVersion!;
        var msg = $"Note Manager će preuzeti verziju {v}, proveriti njen digitalni potpis, napraviti i proveriti rezervnu kopiju podataka i ponovo se pokrenuti.\n" +
                  "Svi tabovi, istorija, statistika i podešavanja ostaju sačuvani. Ako bilo koji korak ne uspe, ništa se ne instalira.\n\nNovosti:\n" + NotesToText(Updates.AvailableNotes);
        if (!await UiX.Confirm($"Ažurirati na verziju {v}?", msg, "Ažuriraj i pokreni ponovo", "Kasnije")) return;

        CommitFocusedField();
        ShowMessage(InfoBarSeverity.Informational, "Ažuriranje", "Preuzimanje… 0%");
        var err = await Updates.InstallAsync(
            p => _dq.TryEnqueue(() => { if (MessageBar.IsOpen) MessageBar.Message = $"Preuzimanje… {p}%"; }),
            Services,
            PrepareForUpdateRestart,
            RestoreAfterFailedUpdate);

        // ovde se stiže samo ako ažuriranje nije primenjeno
        RestoreAfterFailedUpdate();
        ShowMessage(InfoBarSeverity.Error, "Ažuriranje nije završeno", err ?? "Nepoznata greška.");
    }

    /// <summary>Sinhrono čuva sve pre rezervne kopije i instalacije.</summary>
    private void PrepareForUpdateRestart()
    {
        _saveTimer.Stop();
        CommitFocusedField();
        // od ovog trenutka izmene se ne bi sačuvale — editor se zaključava do instalacije ili povratka
        EditorView.IsHitTestVisible = false;
        EditorView.Opacity = 0.6;
        Services.Db.SaveSession(SnapshotTabs(), _active?.TabId);
        foreach (var t in _tabs.Where(t => t.Counted)) Services.Db.UpdateCountedEntry(t.EntryId, t.Fields);
        CapturePlacement();
        Services.SaveSettingsNow();
        _exiting = true;
        try { Tray?.Dispose(); } catch { }
        Tray = null;
    }

    /// <summary>Vraća aplikaciju u normalan rad kada ažuriranje ne uspe (tray, automatsko čuvanje).</summary>
    private void RestoreAfterFailedUpdate()
    {
        _exiting = false;
        EditorView.IsHitTestVisible = true;
        EditorView.Opacity = 1;
        if (Tray == null) InitTray();
        ScheduleSave();
    }
}
