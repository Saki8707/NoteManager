using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Config;
using NoteManager.Core.Models;
using NoteManager.Core.Services;
using Windows.Foundation.Collections;

namespace NoteManager.App;

public sealed partial class MainWindow
{
    private readonly List<TabState> _tabs = new();
    private TabState? _active;
    private bool _syncingTabs;

    private sealed class TabUi
    {
        public required TabState State;
        public required Microsoft.UI.Xaml.Shapes.Ellipse Dot;
        public required TextBlock Title;
    }

    private void LoadSession()
    {
        List<TabState> tabs; string? activeId; int failed;
        try { (tabs, activeId, failed) = Services.Db.LoadSession(); }
        catch (Exception ex) { Log.Error("load-session", ex); tabs = new(); activeId = null; failed = 1; }
        if (failed > 0)
            ShowMessage(InfoBarSeverity.Warning, "Neki tabovi nisu vraćeni",
                "Sačuvani podaci za deo tabova nisu mogli da se pročitaju (npr. drugi Windows korisnik ili oštećen zapis).");
        foreach (var t in tabs)
        {
            t.Fields ??= new NoteFields();
            t.CopiedHashes ??= new();
            EntryLogic.PurgeExpiredUndo(t, S.Storage.RetentionDays, DateTimeOffset.Now);
        }
        if (tabs.Count == 0) tabs.Add(TabState.CreateEmpty());
        _syncingTabs = true;
        foreach (var t in tabs) AddTabItem(t, Tabs.TabItems.Count);
        _syncingTabs = false;
        var active = tabs.FirstOrDefault(t => t.TabId == activeId) ?? tabs[0];
        SelectTab(active);
    }

    internal IReadOnlyList<TabState> OpenTabs => _tabs;
    internal TabState? ActiveTab => _active;

    private TabViewItem AddTabItem(TabState state, int index)
    {
        var dot = UiX.Dot(S.Menus.ColorFor(state.Fields.Status));
        var title = new TextBlock { Text = state.AutoTitle, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 160, VerticalAlignment = VerticalAlignment.Center };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(dot);
        header.Children.Add(title);
        var item = new TabViewItem { Header = header, Tag = new TabUi { State = state, Dot = dot, Title = title } };
        item.ContextFlyout = BuildTabMenu(item);
        UpdateTabAccessibility(item);
        _tabs.Insert(Math.Min(index, _tabs.Count), state);
        Tabs.TabItems.Insert(Math.Min(index, Tabs.TabItems.Count), item);
        return item;
    }

    private static TabUi? UiOf(object? item) => (item as TabViewItem)?.Tag as TabUi;

    private TabViewItem? ItemOf(TabState state) =>
        Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(i => UiOf(i)?.State == state);

    private void UpdateTabHeader(TabState state)
    {
        var item = ItemOf(state);
        var ui = UiOf(item);
        if (ui == null || item == null) return;
        ui.Title.Text = state.AutoTitle;
        ui.Dot.Fill = new SolidColorBrush(UiX.ParseColor(S.Menus.ColorFor(state.Fields.Status)));
        UpdateTabAccessibility(item);
    }

    private static void UpdateTabAccessibility(TabViewItem item)
    {
        var ui = UiOf(item);
        if (ui == null) return;
        var status = string.IsNullOrEmpty(ui.State.Fields.Status) ? "bez statusa" : ui.State.Fields.Status;
        ToolTipService.SetToolTip(item, $"{ui.State.AutoTitle} — Status: {status}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, $"{ui.State.AutoTitle}, status: {status}");
    }

    internal void RefreshAllTabHeaders()
    {
        foreach (var t in _tabs) UpdateTabHeader(t);
    }

    private MenuFlyout BuildTabMenu(TabViewItem item)
    {
        var m = new MenuFlyout();
        void Add(string text, string glyph, Action a)
        {
            var mi = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            mi.Click += (_, _) => a();
            m.Items.Add(mi);
        }
        Add("Novi tab", "", () => NewTab());
        Add("Dupliraj tab", "", () => { if (UiOf(item) is { } u) DuplicateTab(u.State); });
        Add("Preimenuj tab", "", async () => { if (UiOf(item) is { } u) await RenameTab(u.State); });
        Add("Vrati zatvoreni tab", "", async () => await ReopenClosedTab());
        m.Items.Add(new MenuFlyoutSeparator());
        Add("Zatvori tab", "", async () => { if (UiOf(item) is { } u) await CloseTab(u.State); });
        Add("Zatvori ostale tabove", "", async () => { if (UiOf(item) is { } u) await CloseMany(_tabs.Where(t => t != u.State).ToList()); });
        Add("Zatvori sve tabove", "", async () => await CloseMany(_tabs.ToList()));
        return m;
    }

    internal void SelectTab(TabState state)
    {
        var item = ItemOf(state);
        if (item != null && !ReferenceEquals(Tabs.SelectedItem, item)) Tabs.SelectedItem = item;
        else if (item != null) ActivateTab(state);
    }

    private void ActivateTab(TabState state)
    {
        if (_active == state && !_editorDirtyLoad) return;
        CommitFocusedField();
        _active = state;
        _editorDirtyLoad = false;
        MessageBar.IsOpen = false;
        LoadTabIntoEditor(state);
        ScheduleSave();
    }

    private bool _editorDirtyLoad;

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTabs) return;
        if (UiOf(Tabs.SelectedItem) is { } ui)
        {
            ActivateTab(ui.State);
            if (_page != null) ShowEditor();
        }
    }

    private void Tabs_AddTabButtonClick(TabView sender, object args) => NewTab();

    private async void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (UiOf(args.Tab) is { } ui) await CloseTab(ui.State);
    }

    private void Tabs_TabItemsChanged(TabView sender, IVectorChangedEventArgs args) => SyncOrderFromTabView();

    private void Tabs_TabDragCompleted(TabView sender, TabViewTabDragCompletedEventArgs args) => SyncOrderFromTabView();

    /// <summary>Redosled modela prati redosled tabova posle prevlačenja.</summary>
    private void SyncOrderFromTabView()
    {
        if (_syncingTabs) return;
        var order = Tabs.TabItems.OfType<TabViewItem>().Select(i => UiOf(i)?.State).Where(s => s != null).Cast<TabState>().ToList();
        if (order.Count == _tabs.Count && !order.SequenceEqual(_tabs))
        {
            _tabs.Clear();
            _tabs.AddRange(order);
            ScheduleSave();
        }
    }

    internal TabState NewTab(TabState? state = null, int? index = null)
    {
        state ??= TabState.CreateEmpty();
        int idx = index ?? Tabs.TabItems.Count;
        _syncingTabs = true;
        var item = AddTabItem(state, idx);
        _syncingTabs = false;
        Tabs.SelectedItem = item;
        ActivateTab(state);
        if (_page != null) ShowEditor();
        ScheduleSave();
        if (state.Fields.HasAnyInput == false) _dq.TryEnqueue(() => UserBox.Focus(FocusState.Programmatic));
        return state;
    }

    private void DuplicateTab(TabState src)
    {
        CommitFocusedField();
        var dup = src.Duplicate(); // novi identifikator taba i unosa
        NewTab(dup, _tabs.IndexOf(src) + 1);
    }

    private async Task RenameTab(TabState t)
    {
        var name = await UiX.Prompt("Preimenuj tab", "Naziv taba (prazno = automatski naziv)", t.CustomTitle ?? t.AutoTitle);
        if (name == null) return;
        t.CustomTitle = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        UpdateTabHeader(t);
        ScheduleSave();
    }

    internal async Task CloseTab(TabState t, bool confirm = true)
    {
        CommitFocusedField();
        if (confirm && EntryLogic.IsUnfinished(t, S.Formats))
        {
            if (!await UiX.Confirm("Zatvoriti tab?", $"Unos „{t.AutoTitle}“ nije kopiran. Tab možete kasnije vratiti opcijom „Vrati zatvoreni tab“.", "Zatvori", "Otkaži"))
                return;
        }
        await PushClosed(t);
        RemoveTab(t);
        if (_tabs.Count == 0) NewTab();
        ScheduleSave();
    }

    private async Task CloseMany(List<TabState> list)
    {
        if (list.Count == 0) return;
        CommitFocusedField();
        int unfinished = list.Count(t => EntryLogic.IsUnfinished(t, S.Formats));
        if (unfinished > 0 &&
            !await UiX.Confirm("Zatvoriti tabove?", $"{unfinished} od {list.Count} tabova ima unos koji nije kopiran. Zatvoreni tabovi se mogu vratiti.", "Zatvori", "Otkaži"))
            return;
        foreach (var t in list) await PushClosed(t);
        foreach (var t in list) RemoveTab(t);
        if (_tabs.Count == 0) NewTab();
        else if (_active == null || !_tabs.Contains(_active)) SelectTab(_tabs[0]);
        ScheduleSave();
    }

    private async Task PushClosed(TabState t)
    {
        if (!t.Fields.HasAnyInput && t.Undo == null) return;
        var clone = Clone(t);
        try { await Task.Run(() => Services.Db.PushClosedTab(clone)); }
        catch (Exception ex) { Log.Error("push-closed", ex); }
    }

    private void RemoveTab(TabState t)
    {
        var item = ItemOf(t);
        _syncingTabs = true;
        int idx = _tabs.IndexOf(t);
        _tabs.Remove(t);
        if (item != null) Tabs.TabItems.Remove(item);
        _syncingTabs = false;
        if (_active == t)
        {
            _active = null;
            if (_tabs.Count > 0) SelectTab(_tabs[Math.Clamp(idx - 1, 0, _tabs.Count - 1)]);
        }
    }

    internal async Task ReopenClosedTab()
    {
        TabState? t;
        try { t = await Task.Run(() => Services.Db.PopClosedTab()); }
        catch (Exception ex) { Log.Error("pop-closed", ex); t = null; }
        if (t == null) { ShowToast("Nema zatvorenih tabova za vraćanje.", error: true); return; }
        t.TabId = Guid.NewGuid().ToString("N");
        t.Fields ??= new(); t.CopiedHashes ??= new();
        if (_tabs.Any(o => o.EntryId == t.EntryId))
        {
            // isti unos je već otvoren — vraćeni tab postaje nezavisan unos
            t.EntryId = Guid.NewGuid().ToString("N");
            t.Counted = false;
            t.CopiedHashes.Clear();
        }
        EntryLogic.PurgeExpiredUndo(t, S.Storage.RetentionDays, DateTimeOffset.Now);
        NewTab(t);
    }

    internal void SelectNextTab(int delta)
    {
        if (_tabs.Count < 2 || _active == null) return;
        int i = _tabs.IndexOf(_active);
        SelectTab(_tabs[((i + delta) % _tabs.Count + _tabs.Count) % _tabs.Count]);
    }

    /// <summary>Otvara unos iz istorije (isti identifikator, bez ponovnog brojanja).</summary>
    internal async Task OpenHistoryEntry(HistoryEntry h)
    {
        var existing = _tabs.FirstOrDefault(t => t.EntryId == h.EntryId);
        if (existing != null) { SelectTab(existing); ShowEditor(); return; }
        bool counted = false;
        try { counted = await Task.Run(() => Services.Db.IsCounted(h.EntryId)); } catch { }
        var t = new TabState
        {
            EntryId = h.EntryId,
            Fields = h.Fields.Clone(),
            CopiedHashes = new(h.CopiedHashes),
            Counted = counted,
            AutoNewTabDone = true,
        };
        NewTab(t);
    }

    internal static TabState Clone(TabState t) =>
        JsonSerializer.Deserialize<TabState>(JsonSerializer.Serialize(t, Json.Compact), Json.Compact)!;

    internal List<TabState> SnapshotTabs() => _tabs.Select(Clone).ToList();
}
