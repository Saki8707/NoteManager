using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NoteManager.App.Interop;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Formatting;
using NoteManager.Core.Models;
using NoteManager.Core.Services;
using NoteManager.Core.Shortcuts;
using Windows.System;
using Windows.UI.Core;

namespace NoteManager.App;

public sealed partial class MainWindow
{
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly SemaphoreSlim _copyGate = new(1, 1);

    // ------------------------------------------------------------------ Copy

    private async void CopyCrm_Click(object sender, RoutedEventArgs e) => await CopyMain(CopyKind.Crm);
    private async void CopyKayako_Click(object sender, RoutedEventArgs e) => await CopyMain(CopyKind.Kayako);
    private async void CopyExcel_Click(object sender, RoutedEventArgs e) => await CopyMain(CopyKind.Excel);

    /// <summary>
    /// Glavni Copy: upis u clipboard → provera → indikator, istorija, brojač → obaveštenje.
    /// Uspeh se prijavljuje tek posle stvarnog upisa u clipboard.
    /// </summary>
    internal async Task CopyMain(CopyKind kind)
    {
        if (_active == null) return;
        if (!await _copyGate.WaitAsync(0)) return;
        try
        {
            CommitFocusedField();
            var tab = _active;
            var output = S.Formats.Render(kind, tab.Fields);
            string? html = kind == CopyKind.Excel ? FormatEngine.BuildCfHtml(S.Formats.ExcelHtml(tab.Fields)) : null;
            var name = CopyKindNames.Display(kind);
            var res = ClipboardService.SetText(FormatEngine.ToClipboardText(output), html, S.General.ExcludeFromClipboardHistory, Hwnd);
            if (!res.Success)
            {
                ShowToast($"{name} – greška pri kopiranju: {res.Error}", error: true);
                return;
            }

            tab.CopiedHashes[CopyFormats.Key(kind)] = FormatEngine.Hash(output);
            tab.LastActivity = DateTimeOffset.Now;
            var clone = Clone(tab);
            string? dbError = null;
            try
            {
                await Task.Run(() => new CopyRecorder(Services.Db).RecordSuccess(clone, kind, output));
                tab.Counted = true;
            }
            catch (Exception ex)
            {
                Log.Error("copy-record", ex);
                dbError = "upis u istoriju nije uspeo";
            }
            if (_active == tab) { UpdateIndicators(); UpdateEntryState(); }
            await RefreshCounterAsync();
            if (dbError == null) ShowToast($"{name} – uspešno kopirano");
            else ShowToast($"{name} – kopirano, ali {dbError}", error: true);

            if (EntryLogic.ShouldOpenAutoNewTab(tab, kind, S.General, S.Formats))
            {
                tab.AutoNewTabDone = true;
                NewTab();
            }
            ScheduleSave();
        }
        finally { _copyGate.Release(); }
    }

    /// <summary>Pojedinačno kopiranje vrednosti polja — ne menja indikatore ni brojač.</summary>
    internal void CopySingle(string label, string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        var res = ClipboardService.SetText(FormatEngine.ToClipboardText(value), null, S.General.ExcludeFromClipboardHistory, Hwnd);
        if (res.Success) ShowToast($"{label} – kopirano");
        else ShowToast($"{label} – greška pri kopiranju: {res.Error}", error: true);
    }

    /// <summary>Kopiranje izlaza bez otvaranja unosa (npr. iz istorije).</summary>
    internal void CopyOutput(CopyKind kind, NoteFields f)
    {
        var output = S.Formats.Render(kind, f);
        string? html = kind == CopyKind.Excel ? FormatEngine.BuildCfHtml(S.Formats.ExcelHtml(f)) : null;
        var res = ClipboardService.SetText(FormatEngine.ToClipboardText(output), html, S.General.ExcludeFromClipboardHistory, Hwnd);
        var name = CopyKindNames.Display(kind);
        if (res.Success) ShowToast($"{name} – uspešno kopirano");
        else ShowToast($"{name} – greška pri kopiranju: {res.Error}", error: true);
    }

    private void CopyMenuValue_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null || sender is not FrameworkElement fe) return;
        CommitFocusedField();
        var f = _active.Fields;
        var (label, value) = (fe.Tag as string) switch
        {
            "user" => ("User", f.User),
            "inc" => ("INC", f.Inc),
            "problem" => ("Opis problema", f.Problem),
            "kayako" => ("Napomena za Kayako", f.KayakoNote),
            "portal" => ("Napomena za portal", f.PortalNote),
            "category" => ("Kategorija", f.Category),
            "status" => ("Status", f.Status),
            _ => ("Pozvan", f.Called),
        };
        if (string.IsNullOrEmpty(value)) { ShowToast($"{label} – polje je prazno", error: true); return; }
        CopySingle(label, value);
    }

    // ------------------------------------------------------------------ Clear / Undo

    private void Clear_Click(object sender, RoutedEventArgs e) => ClearActive();
    private async void UndoClear_Click(object sender, RoutedEventArgs e) => await UndoClearActive();

    internal void ClearActive()
    {
        if (_active == null) return;
        CommitFocusedField();
        EntryLogic.Clear(_active, DateTimeOffset.Now);
        _dupDismissed.Remove(_active.TabId);
        MessageBar.IsOpen = false;
        LoadTabIntoEditor(_active);
        UpdateTabHeader(_active);
        ScheduleSave();
    }

    internal async Task UndoClearActive()
    {
        var tab = _active;
        if (tab?.Undo == null) return;
        CommitFocusedField();
        if (EntryLogic.UndoNeedsConfirmation(tab) &&
            !await UiX.Confirm("Vratiti obrisan unos?", "Posle brisanja je unet novi sadržaj. Undo Clear će ga zameniti prethodnim stanjem.", "Vrati", "Otkaži"))
            return;
        if (_active != tab) return;
        EntryLogic.UndoClear(tab, DateTimeOffset.Now);
        LoadTabIntoEditor(tab);
        UpdateTabHeader(tab);
        ScheduleSave();
    }

    // ------------------------------------------------------------------ brojač

    internal async Task RefreshCounterAsync()
    {
        try
        {
            var n = await Task.Run(() => Services.Db.ProcessedSinceReset());
            CounterText.Text = $"Obrađeno: {n}";
        }
        catch (Exception ex) { Log.Error("counter", ex); }
    }

    private async void ResetCounter_Click(object sender, RoutedEventArgs e) => await ResetCounterAsync();

    internal async Task<bool> ResetCounterAsync()
    {
        if (!await UiX.Confirm("Resetovati brojač?", "Brojač „Obrađeno“ kreće od nule (početak smene). Zbirna statistika i istorija se ne brišu; već uračunati unosi se neće ponovo brojati.", "Resetuj", "Otkaži"))
            return false;
        await Task.Run(() => Services.Db.ResetCounter());
        await RefreshCounterAsync();
        return true;
    }

    // ------------------------------------------------------------------ automatsko čuvanje

    internal void ScheduleSave()
    {
        if (_exiting) return;
        SetSaveStatus("Čuvanje...", false);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SetSaveStatus(string text, bool error)
    {
        SaveStatusText.Text = text;
        if (error) SaveStatusText.Foreground = new SolidColorBrush(UiX.ParseColor("#EF4444"));
        else SaveStatusText.ClearValue(TextBlock.ForegroundProperty);
    }

    /// <summary>Transakcioni upis svih tabova u pozadini; status „Automatski sačuvano“ tek posle uspešnog upisa.</summary>
    internal async Task SaveNowAsync()
    {
        if (_exiting) return;
        var snapshot = SnapshotTabs();
        var activeId = _active?.TabId;
        await _saveGate.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                Services.Db.SaveSession(snapshot, activeId);
                foreach (var t in snapshot.Where(t => t.Counted)) Services.Db.UpdateCountedEntry(t.EntryId, t.Fields);
            });
            if (!_saveTimer.IsRunning) SetSaveStatus("Automatski sačuvano", false);
        }
        catch (Exception ex)
        {
            Log.Error("autosave", ex);
            SetSaveStatus("Greška pri čuvanju", true);
        }
        finally { _saveGate.Release(); }
    }

    // ------------------------------------------------------------------ prečice

    internal bool CapturingShortcut { get; set; }

    private static KeyMods CurrentMods()
    {
        KeyMods m = KeyMods.None;
        bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
        if (Down(VirtualKey.Control)) m |= KeyMods.Ctrl;
        if (Down(VirtualKey.Shift)) m |= KeyMods.Shift;
        if (Down(VirtualKey.Menu)) m |= KeyMods.Alt;
        if (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows)) m |= KeyMods.Win;
        return m;
    }

    internal static KeyChord? ChordFromKey(VirtualKey key)
    {
        var name = KeyNames.FromVirtualKey((int)key);
        if (name == null) return null;
        return new KeyChord(CurrentMods(), name);
    }

    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (CapturingShortcut || UiX.DialogOpen) return;
        if (S.Shortcuts.Enabled)
        {
            var chord = ChordFromKey(e.Key);
            if (chord is { } c)
            {
                var text = c.ToString();
                foreach (var (action, value) in S.Shortcuts.Local)
                {
                    if (KeyChord.TryParse(value, out var bound) && bound.ToString() == text)
                    {
                        e.Handled = true;
                        ExecuteAction(action, fromGlobal: false);
                        return;
                    }
                }
            }
        }
        if (e.Key == VirtualKey.Escape && _page != null) { e.Handled = true; ShowEditor(); }
    }

    internal async void ExecuteAction(string action, bool fromGlobal)
    {
        try
        {
            switch (action)
            {
                case ShortcutActions.CopyCrm: await CopyMain(CopyKind.Crm); break;
                case ShortcutActions.CopyKayako: await CopyMain(CopyKind.Kayako); break;
                case ShortcutActions.CopyExcel: await CopyMain(CopyKind.Excel); break;
                case ShortcutActions.Clear: ClearActive(); break;
                case ShortcutActions.UndoClear: await UndoClearActive(); break;
                case ShortcutActions.NewTab: if (fromGlobal) ShowFromTray(); NewTab(); break;
                case ShortcutActions.CloseTab: if (_active != null) await CloseTab(_active); break;
                case ShortcutActions.NextTab: SelectNextTab(1); break;
                case ShortcutActions.PrevTab: SelectNextTab(-1); break;
                case ShortcutActions.ReopenTab: await ReopenClosedTab(); break;
                case ShortcutActions.Recognize:
                    if (fromGlobal) ShowFromTray();
                    ShowEditor();
                    if (string.IsNullOrWhiteSpace(_active?.Fields.Paste)) PasteBox.Focus(FocusState.Programmatic);
                    else await RecognizeAsync();
                    break;
                case ShortcutActions.History: if (fromGlobal) ShowFromTray(); TogglePage("history"); break;
                case ShortcutActions.Templates: if (fromGlobal) ShowFromTray(); TogglePage("templates"); break;
                case ShortcutActions.Statistics: if (fromGlobal) ShowFromTray(); TogglePage("stats"); break;
                case ShortcutActions.Settings: if (fromGlobal) ShowFromTray(); TogglePage("settings"); break;
                case ShortcutActions.ShowApp:
                    if (fromGlobal && AppWindow.IsVisible && Native.IsIconic(Hwnd) == false && S.General.CloseToTray) AppWindow.Hide();
                    else ShowFromTray();
                    break;
                case ShortcutActions.ToggleCompact:
                    S.Appearance.Compact = !S.Appearance.Compact;
                    ApplyCompact();
                    _ = Services.SaveSettingsAsync();
                    ShowToast(S.Appearance.Compact ? "Kompaktni režim uključen" : "Standardni režim");
                    break;
            }
        }
        catch (Exception ex) { Log.Error("action", ex); }
    }

    internal void ApplyGlobalHotkeys()
    {
        if (Tray == null) return;
        var map = S.Shortcuts.GlobalEnabled
            ? S.Shortcuts.Global.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value)
            : new Dictionary<string, string>();
        GlobalHotkeyFailures = Tray.SetHotkeys(map);
    }
}
