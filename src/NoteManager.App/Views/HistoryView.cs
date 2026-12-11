using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Models;

namespace NoteManager.App.Views;

/// <summary>Istorija: pretraga, filteri, sortiranje, ponovno otvaranje, kopiranje i brisanje.</summary>
internal sealed class HistoryView : UserControl
{
    private readonly MainWindow _w;
    private List<HistoryEntry> _all = new();
    private readonly TextBox _search = new() { PlaceholderText = "Pretraga po user-u, INC broju ili napomeni", MinWidth = 280 };
    private readonly ComboBox _cat = new() { Header = "Kategorija", MinWidth = 130 };
    private readonly ComboBox _status = new() { Header = "Status", MinWidth = 130 };
    private readonly ComboBox _called = new() { Header = "Pozvan", MinWidth = 100 };
    private readonly ComboBox _sort = new() { Header = "Sortiranje", MinWidth = 150 };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Multiple };
    private readonly TextBlock _count = UiX.Caption("");
    private const string All = "Sve";

    public HistoryView(MainWindow w)
    {
        _w = w;
        _sort.ItemsSource = new[] { "Najnovije prvo", "Najstarije prvo" };
        _sort.SelectedIndex = 0;
        _called.ItemsSource = new[] { All, "Da", "(prazno)" };
        _called.SelectedIndex = 0;

        _search.TextChanged += (_, _) => Render();
        foreach (var c in new[] { _cat, _status, _called, _sort }) c.SelectionChanged += (_, _) => Render();

        var retention = w.S.Storage.RetentionDays <= 0
            ? "Automatsko brisanje istorije je isključeno."
            : $"Unosi se automatski brišu {(w.S.Storage.RetentionDays == 1 ? "24 sata" : w.S.Storage.RetentionDays + " dana")} posle poslednjeg kopiranja.";

        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var c in new UIElement[] { _cat, _status, _called, _sort }) filters.Children.Add(c);

        var actions = UiX.Row(8,
            UiX.Button("Otvori izabrane", async (_, _) => { foreach (var h in Selected()) await _w.OpenHistoryEntry(h); }, ""),
            UiX.Button("Obriši izabrane", async (_, _) => await DeleteSelected(), ""),
            UiX.Button("Obriši sve", async (_, _) => await DeleteAll(), ""),
            _count);

        var top = UiX.Column(10, _search, new ScrollViewer { Content = filters, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled, HorizontalScrollMode = ScrollMode.Auto }, actions, UiX.Caption(retention));
        var grid = new Grid { Padding = new Thickness(16, 4, 16, 12), RowSpacing = 10 };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(top);
        Grid.SetRow(_list, 1);
        grid.Children.Add(_list);
        Content = grid;
        Loaded += async (_, _) => await Reload();
    }

    private async Task Reload()
    {
        try { _all = await Task.Run(() => _w.Services.Db.GetHistory()); }
        catch (Exception ex) { Log.Error("history-load", ex); _all = new(); }
        FillFilter(_cat, _w.S.Menus.Categories.Concat(_all.Select(h => h.Fields.Category)));
        FillFilter(_status, _w.S.Menus.Statuses.Concat(_all.Select(h => h.Fields.Status)));
        Render();
    }

    private static void FillFilter(ComboBox c, IEnumerable<string> values)
    {
        var sel = c.SelectedItem as string ?? All;
        var items = new List<string> { All, "(prazno)" };
        items.AddRange(values.Where(v => !string.IsNullOrEmpty(v)).Distinct());
        c.ItemsSource = items;
        c.SelectedItem = items.Contains(sel) ? sel : All;
    }

    private static bool Match(string filter, string value) =>
        filter == All || (filter == "(prazno)" ? string.IsNullOrEmpty(value) : value == filter);

    private IEnumerable<HistoryEntry> Filtered()
    {
        var q = _search.Text.Trim();
        var cat = _cat.SelectedItem as string ?? All;
        var st = _status.SelectedItem as string ?? All;
        var called = _called.SelectedItem as string ?? All;
        var items = _all.Where(h =>
            Match(cat, h.Fields.Category) && Match(st, h.Fields.Status) && Match(called, h.Fields.Called) &&
            (q.Length == 0 ||
             h.Fields.User.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
             h.Fields.Inc.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
             h.Fields.KayakoNote.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
             h.Fields.PortalNote.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
             h.Fields.Problem.Contains(q, StringComparison.CurrentCultureIgnoreCase)));
        return _sort.SelectedIndex == 1 ? items.OrderBy(h => h.UpdatedAt) : items.OrderByDescending(h => h.UpdatedAt);
    }

    private void Render()
    {
        _list.Items.Clear();
        var items = Filtered().ToList();
        foreach (var h in items) _list.Items.Add(new ListViewItem { Content = BuildRow(h), Tag = h, Padding = new Thickness(8, 6, 8, 6) });
        _count.Text = $"Prikazano {items.Count} od {_all.Count}";
        if (_all.Count == 0)
            _list.Items.Add(new ListViewItem { Content = UiX.Caption("Istorija je prazna. Unos se upisuje posle prvog uspešnog Copy CRM / Kayako / Excel."), IsEnabled = false });
    }

    private UIElement BuildRow(HistoryEntry h)
    {
        var f = h.Fields;
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var time = UiX.Column(2, UiX.Text(h.UpdatedAt.ToString("HH:mm"), 14, bold: true), UiX.Text(h.UpdatedAt.ToString("dd.MM."), 12, secondary: true));
        g.Children.Add(time);

        var title = UiX.Row(8,
            UiX.Dot(_w.S.Menus.ColorFor(f.Status)),
            UiX.Text(string.IsNullOrEmpty(f.User) ? "(bez user-a)" : f.User, 14, bold: true),
            UiX.Text(f.Inc, 13, secondary: true));
        var meta = string.Join(" · ", new[] { f.Category, string.IsNullOrEmpty(f.Status) ? "bez statusa" : f.Status, f.Called == "Da" ? "Pozvan: Da" : "" }.Where(s => !string.IsNullOrEmpty(s)));
        var note = string.IsNullOrEmpty(f.KayakoNote) ? f.Problem : f.KayakoNote;
        var noteText = UiX.Text(Excerpt(note), 12, secondary: true);
        noteText.TextTrimming = TextTrimming.CharacterEllipsis;
        var mid = UiX.Column(2, title, UiX.Text(meta, 12, secondary: true), noteText);
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);

        var copyFlyout = new MenuFlyout();
        foreach (var k in CopyKindNames.All)
        {
            var mi = new MenuFlyoutItem { Text = "Copy " + CopyKindNames.Display(k) };
            var kind = k;
            mi.Click += (_, _) => _w.CopyOutput(kind, f);
            copyFlyout.Items.Add(mi);
        }
        var copyBtn = new DropDownButton { Content = new FontIcon { Glyph = "", FontSize = 13 }, Flyout = copyFlyout };
        ToolTipService.SetToolTip(copyBtn, "Kopiraj bez otvaranja");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(copyBtn, "Kopiraj bez otvaranja");
        var buttons = UiX.Row(4,
            UiX.IconButton("", "Otvori u tabu", async (_, _) => await _w.OpenHistoryEntry(h)),
            copyBtn,
            UiX.IconButton("", "Obriši", async (_, _) => await Delete(new[] { h })));
        Grid.SetColumn(buttons, 2);
        g.Children.Add(buttons);
        g.DoubleTapped += async (_, _) => await _w.OpenHistoryEntry(h);
        return g;
    }

    private static string Excerpt(string s)
    {
        s = (s ?? "").Replace("\r", " ").Replace("\n", " ");
        return s.Length > 140 ? s[..140] + "…" : s;
    }

    private List<HistoryEntry> Selected() =>
        _list.SelectedItems.OfType<ListViewItem>().Select(i => i.Tag).OfType<HistoryEntry>().ToList();

    private async Task DeleteSelected()
    {
        var sel = Selected();
        if (sel.Count == 0) { _w.ShowToast("Nijedan unos nije izabran.", error: true); return; }
        await Delete(sel);
    }

    private async Task Delete(IReadOnlyList<HistoryEntry> items)
    {
        if (items.Count > 1 && !await UiX.Confirm("Obrisati izabrane unose?", $"Iz istorije će biti obrisano {items.Count} unosa. Otvoreni tabovi i statistika ostaju.", "Obriši", "Otkaži", destructive: true))
            return;
        await Task.Run(() => _w.Services.Db.DeleteHistory(items.Select(i => i.EntryId)));
        _w.ShowToast(items.Count == 1 ? "Unos je obrisan iz istorije" : $"Obrisano {items.Count} unosa");
        await Reload();
    }

    private async Task DeleteAll()
    {
        if (_all.Count == 0) return;
        if (!await UiX.Confirm("Obrisati celu istoriju?", $"Biće obrisano svih {_all.Count} unosa iz istorije i lista zatvorenih tabova. Ova radnja se ne može poništiti. Aktivni tabovi, šabloni, podešavanja i zbirna statistika ostaju.", "Obriši sve", "Otkaži", destructive: true))
            return;
        await Task.Run(() => _w.Services.Db.DeleteAllHistory());
        _w.ShowToast("Istorija je obrisana");
        await Reload();
    }
}
