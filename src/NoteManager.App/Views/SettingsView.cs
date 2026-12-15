using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NoteManager.App.Interop;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Config;
using NoteManager.Core.Formatting;
using NoteManager.Core.Models;
using NoteManager.Core.Shortcuts;
using NoteManager.Core.Text;

namespace NoteManager.App.Views;

/// <summary>Podešavanja: sve sekcije iz specifikacije.</summary>
internal sealed partial class SettingsView : UserControl
{
    private readonly MainWindow _w;
    private readonly ListView _nav = new() { SelectionMode = ListViewSelectionMode.Single, Width = 210 };
    private readonly ScrollViewer _content = new() { Padding = new Thickness(8, 0, 16, 16) };
    private readonly DispatcherQueueTimer _saveTimer;
    private AppSettings S => _w.S;

    private static readonly (string Id, string Label, string Glyph)[] Sections =
    {
        ("general", "Opšta podešavanja", ""),
        ("menus", "Padajući meniji", ""),
        ("formats", "Copy formati", ""),
        ("shortcuts", "Prečice", ""),
        ("replacements", "Zamene teksta", ""),
        ("storage", "Čuvanje podataka", ""),
        ("notifications", "Obaveštenja", ""),
        ("appearance", "Izgled", ""),
        ("transfer", "Export/Import", ""),
        ("updates", "Ažuriranja", "\uE895"),
        ("about", "O aplikaciji", ""),
    };

    public SettingsView(MainWindow w)
    {
        _w = w;
        _saveTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => _ = _w.Services.SaveSettingsAsync();

        foreach (var (id, label, glyph) in Sections)
            _nav.Items.Add(new ListViewItem { Content = UiX.Row(10, new FontIcon { Glyph = glyph, FontSize = 14 }, UiX.Text(label)), Tag = id });
        _nav.SelectionChanged += (_, _) => { if (_nav.SelectedItem is ListViewItem i) Show((string)i.Tag); };

        var grid = new Grid { ColumnSpacing = 8, Padding = new Thickness(8, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(_nav);
        Grid.SetColumn(_content, 1);
        grid.Children.Add(_content);
        Content = grid;
        _nav.SelectedIndex = 0;
        Unloaded += (_, _) => { if (_saveTimer.IsRunning) { _saveTimer.Stop(); _ = _w.Services.SaveSettingsAsync(); } _w.CapturingShortcut = false; };
    }

    private void Changed()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Show(string id)
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(UiX.Header(Sections.First(s => s.Id == id).Label));
        switch (id)
        {
            case "general": BuildGeneral(panel); break;
            case "menus": BuildMenus(panel); break;
            case "formats": BuildFormats(panel); break;
            case "shortcuts": BuildShortcuts(panel); break;
            case "replacements": BuildReplacements(panel); break;
            case "storage": BuildStorage(panel); break;
            case "notifications": BuildNotifications(panel); break;
            case "appearance": BuildAppearance(panel); break;
            case "transfer": BuildTransfer(panel); break;
            case "updates": BuildUpdates(panel); break;
            case "about": BuildAbout(panel); break;
        }
        _content.Content = panel;
        _content.ChangeView(null, 0, null, true);
    }

    // ================================================================== Opšta

    private void BuildGeneral(StackPanel p)
    {
        var g = S.General;
        p.Children.Add(UiX.Toggle("Dugme X minimizuje aplikaciju u system tray (umesto zatvaranja)", g.CloseToTray, v => { g.CloseToTray = v; Changed(); }));
        p.Children.Add(UiX.Toggle("Pokreni sa Windowsom", g.StartWithWindows, v => { g.StartWithWindows = v; ApplyAutoStart(); Changed(); }));
        p.Children.Add(UiX.Toggle("Pri automatskom pokretanju, pokreni minimizovano (u tray)", g.StartMinimized, v => { g.StartMinimized = v; ApplyAutoStart(); Changed(); }));

        p.Children.Add(UiX.Text("Automatski novi tab posle kopiranja", 14, bold: true));
        var rb = new RadioButtons();
        rb.Items.Add("Isključeno");
        rb.Items.Add("Posle sva tri Copy formata");
        rb.Items.Add("Posle izabranih dugmadi");
        rb.SelectedIndex = (int)g.AutoNewTab;
        var crm = new CheckBox { Content = "Copy CRM", IsChecked = g.AutoNewTabAfterCrm };
        var kay = new CheckBox { Content = "Copy Kayako", IsChecked = g.AutoNewTabAfterKayako };
        var exc = new CheckBox { Content = "Copy Excel", IsChecked = g.AutoNewTabAfterExcel };
        var boxes = UiX.Row(16, crm, kay, exc);
        boxes.Margin = new Thickness(28, 0, 0, 0);
        void Sync() { foreach (var c in new[] { crm, kay, exc }) c.IsEnabled = g.AutoNewTab == AutoNewTabMode.AfterSelected; }
        rb.SelectionChanged += (_, _) => { g.AutoNewTab = (AutoNewTabMode)Math.Max(0, rb.SelectedIndex); Sync(); Changed(); };
        crm.Click += (_, _) => { g.AutoNewTabAfterCrm = crm.IsChecked == true; Changed(); };
        kay.Click += (_, _) => { g.AutoNewTabAfterKayako = kay.IsChecked == true; Changed(); };
        exc.Click += (_, _) => { g.AutoNewTabAfterExcel = exc.IsChecked == true; Changed(); };
        Sync();
        p.Children.Add(rb);
        p.Children.Add(boxes);
        p.Children.Add(UiX.Caption("Prethodni tab ostaje otvoren. Ponovno kopiranje istog unosa ne otvara dodatne tabove."));

        p.Children.Add(UiX.Toggle("Dugmad „Kopiraj“ pored svakog polja (pojedinačno kopiranje vrednosti)", g.QuickCopy, v => { g.QuickCopy = v; _w.ApplyCopyButtons(); Changed(); }));
        p.Children.Add(UiX.Toggle("Uklanjanje viška razmaka (spoljni, višestruki razmaci i tabovi; prelomi redova ostaju)", g.CleanWhitespace, v => { g.CleanWhitespace = v; Changed(); }));
        p.Children.Add(UiX.Toggle("Ne dozvoli da kopirani tekst uđe u Windows clipboard istoriju (Win+V) i sinhronizaciju", g.ExcludeFromClipboardHistory, v => { g.ExcludeFromClipboardHistory = v; Changed(); }));
        p.Children.Add(UiX.Caption("Ovo je zahtev aplikacije prema Windowsu za svaki kopirani sadržaj; sistemska podešavanja se ne menjaju. Druge aplikacije za praćenje clipboarda mogu i dalje da sačuvaju kopiju."));
    }

    private void ApplyAutoStart()
    {
        try { AutoStart.Apply(S.General.StartWithWindows, S.General.StartMinimized); }
        catch (Exception ex) { Log.Error("autostart", ex); _w.ShowToast("Automatsko pokretanje nije podešeno.", error: true); }
    }

    // ================================================================== Padajući meniji

    private void BuildMenus(StackPanel p)
    {
        p.Children.Add(UiX.Caption("Prazna vrednost je uvek dostupna. Uklanjanje ili promena opcije ne menja stare unose i istoriju — stare vrednosti ostaju vidljive."));
        p.Children.Add(ListEditor("Kategorije", S.Menus.Categories, MenuSettings.DefaultCategories, colors: false));
        p.Children.Add(ListEditor("Statusi", S.Menus.Statuses, MenuSettings.DefaultStatuses, colors: true));
        p.Children.Add(ListEditor("Pozvan", S.Menus.Called, MenuSettings.DefaultCalled, colors: false));
    }

    private UIElement ListEditor(string title, List<string> list, string[] defaults, bool colors)
    {
        var rows = new StackPanel { Spacing = 4 };
        var input = new TextBox { PlaceholderText = "Nova opcija", MinWidth = 220 };
        var err = UiX.Caption("");

        string? Validate(string v, string? except)
        {
            v = v.Trim();
            if (v.Length == 0) return "Opcija ne može biti prazna.";
            if (v.Length > 100) return "Opcija je predugačka.";
            if (list.Any(x => x != except && string.Equals(x, v, StringComparison.CurrentCultureIgnoreCase))) return $"Opcija „{v}“ već postoji.";
            return null;
        }

        void Render()
        {
            rows.Children.Clear();
            if (colors)
            {
                rows.Children.Add(UiX.Row(8, ColorButton("(bez statusa)", () => S.Menus.NoStatusColor, c => S.Menus.NoStatusColor = c), UiX.Text("(bez statusa)", 13, secondary: true)));
            }
            foreach (var item in list.ToList())
            {
                var v = item;
                var g = new Grid { ColumnSpacing = 6 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var left = colors
                    ? UiX.Row(8, ColorButton(v, () => S.Menus.ColorFor(v), c => S.Menus.StatusColors[v] = c), UiX.Text(v))
                    : UiX.Row(8, UiX.Text(v));
                g.Children.Add(left);
                var btns = UiX.Row(0,
                    UiX.IconButton("", "Gore", (_, _) => { Move(list, v, -1); Render(); Changed(); _w.RefreshMenus(); }),
                    UiX.IconButton("", "Dole", (_, _) => { Move(list, v, 1); Render(); Changed(); _w.RefreshMenus(); }),
                    UiX.IconButton("", "Izmeni", async (_, _) =>
                    {
                        var nv = await UiX.Prompt("Izmena opcije", title, v);
                        if (nv == null) return;
                        var e = Validate(nv, v);
                        if (e != null) { err.Text = e; return; }
                        nv = nv.Trim();
                        list[list.IndexOf(v)] = nv;
                        if (colors && S.Menus.StatusColors.Remove(v, out var c)) S.Menus.StatusColors[nv] = c;
                        err.Text = "";
                        Render(); Changed(); _w.RefreshMenus(); _w.RefreshAllTabHeaders();
                    }),
                    UiX.IconButton("", "Ukloni", (_, _) =>
                    {
                        list.Remove(v);
                        Render(); Changed(); _w.RefreshMenus();
                    }));
                Grid.SetColumn(btns, 1);
                g.Children.Add(btns);
                rows.Children.Add(g);
            }
        }

        void DoAdd()
        {
            var e = Validate(input.Text, null);
            if (e != null) { err.Text = e; return; }
            list.Add(input.Text.Trim());
            input.Text = ""; err.Text = "";
            Render(); Changed(); _w.RefreshMenus();
        }
        var add = UiX.Button("Dodaj", (_, _) => DoAdd(), "");
        input.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; DoAdd(); } };
        var reset = UiX.Button("Vrati originalne opcije", async (_, _) =>
        {
            if (!await UiX.Confirm("Vratiti originalne opcije?", $"Meni „{title}“ biće vraćen na podrazumevane opcije.", "Vrati", "Otkaži")) return;
            list.Clear(); list.AddRange(defaults);
            if (colors) { S.Menus.StatusColors = new(MenuSettings.DefaultColors); S.Menus.NoStatusColor = MenuSettings.DefaultNoStatusColor; }
            Render(); Changed(); _w.RefreshMenus(); _w.RefreshAllTabHeaders();
        }, "");
        Render();
        return UiX.Card(UiX.Column(8, UiX.Text(title, 15, bold: true), rows, UiX.Row(8, input, add, reset), err));
    }

    private static void Move<T>(List<T> list, T item, int d)
    {
        int i = list.IndexOf(item), j = i + d;
        if (i < 0 || j < 0 || j >= list.Count) return;
        (list[i], list[j]) = (list[j], list[i]);
    }

    private Button ColorButton(string label, Func<string> get, Action<string> set)
    {
        var swatch = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(UiX.ParseColor(get())) };
        var b = new Button { Content = swatch, Padding = new Thickness(6), MinWidth = 0 };
        ToolTipService.SetToolTip(b, $"Boja: {label} ({get()})");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"Boja za {label}");
        var picker = new ColorPicker { IsAlphaEnabled = false, Color = UiX.ParseColor(get()), IsMoreButtonVisible = false, IsColorChannelTextInputVisible = true };
        var apply = UiX.Button("Primeni", (_, _) => { }, accent: true);
        var flyout = new Flyout { Content = UiX.Column(8, picker, apply) };
        apply.Click += (_, _) =>
        {
            var hex = UiX.ToHex(picker.Color);
            set(hex);
            swatch.Fill = new SolidColorBrush(picker.Color);
            ToolTipService.SetToolTip(b, $"Boja: {label} ({hex})");
            flyout.Hide();
            Changed();
            _w.RefreshAllTabHeaders();
        };
        b.Flyout = flyout;
        return b;
    }

    // ================================================================== Copy formati

    private NoteFields PreviewData()
    {
        var a = _w.ActiveTab;
        if (a != null && a.Fields.HasContent) return a.Fields;
        return new NoteFields
        {
            User = "petar.petrovic", Inc = "INC000012345692", Category = "NET", Status = "Resen", Called = "",
            Problem = "Zali se da ne radi internet", KayakoNote = "TEREN ZAVRŠEN [TEREN]: Zamenjen kabli", PortalNote = "",
        };
    }

    private void BuildFormats(StackPanel p)
    {
        var src = _w.ActiveTab?.Fields.HasContent == true ? "podaci aktivnog taba" : "primer iz specifikacije";
        p.Children.Add(UiX.Caption($"Promenljive: {{user}}, {{inc}}, {{category}}, {{status}}, {{called}}, {{problem}}, {{kayako_note}}, {{portal_note}}. Sve ostalo je običan tekst (razmaci, separatori, prazni redovi). Kod se nikada ne izvršava; {{{{ i }}}} daju doslovne zagrade. Pregled koristi: {src}."));
        p.Children.Add(TemplateEditor("Copy CRM", () => S.Formats.Crm, v => S.Formats.Crm = v, FormatEngine.DefaultCrm, CopyKind.Crm));
        p.Children.Add(TemplateEditor("Copy Kayako", () => S.Formats.Kayako, v => S.Formats.Kayako = v, FormatEngine.DefaultKayako, CopyKind.Kayako));
        p.Children.Add(ExcelEditor());
        p.Children.Add(UiX.Button("Vrati originalne formate za sva tri dugmeta", async (_, _) =>
        {
            if (!await UiX.Confirm("Vratiti sve originalne formate?", "CRM, Kayako i Excel format biće vraćeni na podrazumevane vrednosti.", "Vrati", "Otkaži")) return;
            S.Formats = new CopyFormats();
            Changed();
            Show("formats");
        }, ""));
    }

    private UIElement TemplateEditor(string title, Func<string> get, Action<string> set, string def, CopyKind kind)
    {
        var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, FontFamily = new FontFamily("Consolas") };
        box.Text = get(); // posle AcceptsReturn, da se višeredni format ne odseče
        var warn = UiX.Caption("");
        var preview = new TextBlock { FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        void Update()
        {
            var unknown = FormatEngine.UnknownVariables(box.Text);
            warn.Text = unknown.Count > 0 ? "Nepoznate promenljive (biće kopirane kao tekst): " + string.Join(", ", unknown.Select(u => "{" + u + "}")) : "";
            preview.Text = FormatEngine.Render(box.Text, PreviewData().ToVariables());
        }
        box.TextChanged += (_, _) =>
        {
            set(FormatEngine.NormalizeNewlines(box.Text));
            Update();
            Changed();
        };
        var vars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var v in FormatEngine.Variables)
        {
            var b = new Button { Content = "{" + v + "}", FontSize = 12, Padding = new Thickness(6, 2, 6, 2) };
            ToolTipService.SetToolTip(b, "Ubaci: " + FormatEngine.VariableLabels[v]);
            var token = "{" + v + "}";
            b.Click += (_, _) =>
            {
                int s = Math.Clamp(box.SelectionStart, 0, box.Text.Length);
                box.Text = box.Text[..s] + token + box.Text[s..];
                box.SelectionStart = s + token.Length;
                box.Focus(FocusState.Programmatic);
            };
            vars.Children.Add(b);
        }
        var buttons = UiX.Row(8,
            UiX.Button("Testiraj (kopiraj pregled)", (_, _) => _w.CopyOutput(kind, PreviewData()), ""),
            UiX.Button("Vrati original", (_, _) => { box.Text = def.Replace("\n", "\r"); }, ""));
        Update();
        var previewBorder = new Border
        {
            Child = preview, Padding = new Thickness(10), CornerRadius = new CornerRadius(4),
            Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"],
        };
        return UiX.Card(UiX.Column(8, UiX.Text(title, 15, bold: true), box,
            new ScrollViewer { Content = vars, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled },
            warn, UiX.Text("Pregled", 12, secondary: true), previewBorder, buttons));
    }

    private UIElement ExcelEditor()
    {
        var cols = S.Formats.ExcelColumns;
        var rows = new StackPanel { Spacing = 4 };
        var preview = new StackPanel { Spacing = 2 };
        var err = UiX.Caption("");

        void UpdatePreview()
        {
            preview.Children.Clear();
            var data = PreviewData().ToVariables();
            for (int i = 0; i < cols.Count; i++)
            {
                var v = FormatEngine.CleanCell(FormatEngine.Render(cols[i], data));
                preview.Children.Add(UiX.Text($"{ColName(i)}: {(v.Length == 0 ? "(prazno)" : v)}", 12, secondary: v.Length == 0));
            }
        }

        void Render()
        {
            rows.Children.Clear();
            for (int i = 0; i < cols.Count; i++)
            {
                int idx = i;
                var g = new Grid { ColumnSpacing = 6 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(UiX.Text(ColName(i), 13, bold: true));
                var tb = new TextBox { Text = cols[i], FontFamily = new FontFamily("Consolas") };
                tb.TextChanged += (_, _) => { cols[idx] = tb.Text; UpdatePreview(); Changed(); };
                Grid.SetColumn(tb, 1);
                g.Children.Add(tb);
                var pick = new MenuFlyout();
                foreach (var v in FormatEngine.Variables)
                {
                    var mi = new MenuFlyoutItem { Text = FormatEngine.VariableLabels[v] + "  {" + v + "}" };
                    var token = "{" + v + "}";
                    mi.Click += (_, _) => tb.Text = token;
                    pick.Items.Add(mi);
                }
                var pickBtn = new DropDownButton { Content = new FontIcon { Glyph = "", FontSize = 12 }, Flyout = pick };
                ToolTipService.SetToolTip(pickBtn, "Izaberi polje");
                var btns = UiX.Row(0, pickBtn,
                    UiX.IconButton("", "Pomeri levo", (_, _) => { if (idx > 0) { (cols[idx - 1], cols[idx]) = (cols[idx], cols[idx - 1]); Render(); Changed(); } }),
                    UiX.IconButton("", "Pomeri desno", (_, _) => { if (idx < cols.Count - 1) { (cols[idx + 1], cols[idx]) = (cols[idx], cols[idx + 1]); Render(); Changed(); } }),
                    UiX.IconButton("", "Ukloni kolonu", (_, _) =>
                    {
                        if (cols.Count <= 1) { err.Text = "Mora postojati bar jedna kolona."; return; }
                        cols.RemoveAt(idx); Render(); Changed();
                    }));
                Grid.SetColumn(btns, 2);
                g.Children.Add(btns);
                rows.Children.Add(g);
            }
            UpdatePreview();
        }
        Render();
        var buttons = UiX.Row(8,
            UiX.Button("Dodaj kolonu", (_, _) => { if (cols.Count < 50) { cols.Add(""); Render(); Changed(); } }, ""),
            UiX.Button("Testiraj (kopiraj pregled)", (_, _) => _w.CopyOutput(CopyKind.Excel, PreviewData()), ""),
            UiX.Button("Vrati original", (_, _) => { cols.Clear(); cols.AddRange(FormatEngine.DefaultExcelColumns); Render(); Changed(); }, ""));
        return UiX.Card(UiX.Column(8, UiX.Text("Copy Excel (kolone, odvojene tabulatorom)", 15, bold: true),
            UiX.Caption("Jedan red bez zaglavlja. Prazne kolone zadržavaju mesto. Prelomi redova i tabovi u vrednostima postaju razmak; vrednosti koje počinju sa = + - @ ne postaju Excel formule."),
            rows, err, buttons, UiX.Text("Pregled", 12, secondary: true), preview));
    }

    private static string ColName(int i)
    {
        var s = "";
        i++;
        while (i > 0) { int m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; }
        return s;
    }

    // ================================================================== Prečice

    private void BuildShortcuts(StackPanel p)
    {
        var sc = S.Shortcuts;
        var conflicts = new StackPanel { Spacing = 4 };
        p.Children.Add(UiX.Toggle("Prečice uključene", sc.Enabled, v => { sc.Enabled = v; Changed(); }));
        p.Children.Add(UiX.Toggle("Globalne prečice (rade i kada aplikacija nije u fokusu)", sc.GlobalEnabled, v => { sc.GlobalEnabled = v; Changed(); _w.ApplyGlobalHotkeys(); RenderConflicts(); }));
        p.Children.Add(UiX.Caption("Kliknite u polje i pritisnite željenu kombinaciju. Esc otkazuje, Backspace/Delete briše prečicu. Lokalne prečice rade dok je prozor aktivan; globalne su odvojene i opcione."));

        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Cell(UIElement e, int r, int c) { Grid.SetRow((FrameworkElement)e, r); Grid.SetColumn((FrameworkElement)e, c); grid.Children.Add(e); }
        Cell(UiX.Text("Akcija", 12, bold: true, secondary: true), 0, 0);
        Cell(UiX.Text("Lokalna prečica", 12, bold: true, secondary: true), 0, 1);
        Cell(UiX.Text("Globalna prečica", 12, bold: true, secondary: true), 0, 2);
        int row = 1;
        foreach (var (id, label) in ShortcutActions.All)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(UiX.Text(label), row, 0);
            Cell(CaptureBox(sc.Local, id, false, RenderConflicts), row, 1);
            Cell(CaptureBox(sc.Global, id, true, RenderConflicts), row, 2);
            row++;
        }
        p.Children.Add(UiX.Card(grid));
        p.Children.Add(conflicts);
        p.Children.Add(UiX.Row(8,
            UiX.Button("Vrati originalne prečice", async (_, _) =>
            {
                if (!await UiX.Confirm("Vratiti originalne prečice?", "Lokalne prečice se vraćaju na predložene, a globalne se brišu.", "Vrati", "Otkaži")) return;
                S.Shortcuts.Local = new(ShortcutActions.DefaultLocal);
                S.Shortcuts.Global = ShortcutActions.DefaultLocal.Keys.ToDictionary(k => k, _ => "");
                Changed(); _w.ApplyGlobalHotkeys(); Show("shortcuts");
            }, ""),
            UiX.Button("Isključi sve prečice", (_, _) => { S.Shortcuts.Enabled = false; S.Shortcuts.GlobalEnabled = false; Changed(); _w.ApplyGlobalHotkeys(); Show("shortcuts"); }, "")));

        void RenderConflicts()
        {
            conflicts.Children.Clear();
            var issues = new List<string>();
            foreach (var (chord, actions) in ShortcutConflicts.FindDuplicates(sc.Local))
                issues.Add($"Lokalno: {chord} je dodeljena za više akcija ({string.Join(", ", actions.Select(ShortcutActions.Label))}).");
            foreach (var (chord, actions) in ShortcutConflicts.FindDuplicates(sc.Global))
                issues.Add($"Globalno: {chord} je dodeljena za više akcija ({string.Join(", ", actions.Select(ShortcutActions.Label))}).");
            foreach (var (map, global) in new[] { (sc.Local, false), (sc.Global, true) })
                foreach (var (id, v) in map)
                    if (KeyChord.TryParse(v, out var c) && ShortcutConflicts.CheckReserved(c, global) is { } why)
                        issues.Add($"{(global ? "Globalno" : "Lokalno")}: {c} ({ShortcutActions.Label(id)}) — {why}");
            if (sc.GlobalEnabled)
                foreach (var (a, c) in _w.GlobalHotkeyFailures)
                    issues.Add($"Globalno: {c} ({ShortcutActions.Label(a)}) je zauzeta u Windowsu ili drugoj aplikaciji i nije aktivirana.");
            if (issues.Count == 0) { conflicts.Children.Add(UiX.Caption("Nema konflikata.")); return; }
            var bar = new InfoBar { Severity = InfoBarSeverity.Warning, Title = "Konflikti prečica", Message = string.Join("\n", issues), IsOpen = true, IsClosable = false };
            conflicts.Children.Add(bar);
        }
        RenderConflicts();
    }

    private UIElement CaptureBox(Dictionary<string, string> map, string id, bool global, Action changed)
    {
        var tb = new TextBox { IsReadOnly = true, PlaceholderText = "—", Text = map.GetValueOrDefault(id, "") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tb, (global ? "Globalna prečica za " : "Prečica za ") + ShortcutActions.Label(id));
        tb.GotFocus += (_, _) => { _w.CapturingShortcut = true; tb.PlaceholderText = "Pritisnite kombinaciju…"; };
        tb.LostFocus += (_, _) => { _w.CapturingShortcut = false; tb.PlaceholderText = "—"; };
        tb.PreviewKeyDown += (_, e) =>
        {
            var k = e.Key;
            if (k is Windows.System.VirtualKey.Control or Windows.System.VirtualKey.Shift or Windows.System.VirtualKey.Menu
                or Windows.System.VirtualKey.LeftWindows or Windows.System.VirtualKey.RightWindows
                or Windows.System.VirtualKey.LeftControl or Windows.System.VirtualKey.RightControl
                or Windows.System.VirtualKey.LeftShift or Windows.System.VirtualKey.RightShift
                or Windows.System.VirtualKey.LeftMenu or Windows.System.VirtualKey.RightMenu) { e.Handled = true; return; }
            var chord = MainWindow.ChordFromKey(k);
            e.Handled = true;
            if (chord is not { } c) return;
            if (c.Mods == KeyMods.None && k == Windows.System.VirtualKey.Escape) { _content.Focus(FocusState.Programmatic); return; }
            if (c.Mods == KeyMods.None && k is Windows.System.VirtualKey.Back or Windows.System.VirtualKey.Delete)
            {
                map[id] = ""; tb.Text = "";
            }
            else if (c.Mods == KeyMods.None && k == Windows.System.VirtualKey.Tab) { e.Handled = false; return; }
            else { map[id] = c.ToString(); tb.Text = c.ToString(); }
            Changed();
            if (global) _w.ApplyGlobalHotkeys();
            changed();
        };
        return tb;
    }

    // ================================================================== Zamene teksta

    private void BuildReplacements(StackPanel p)
    {
        var list = S.Replacements;
        p.Children.Add(UiX.Toggle("Automatske zamene uključene", S.ReplacementsEnabled, v => { S.ReplacementsEnabled = v; Changed(); }));
        p.Children.Add(UiX.Caption("Zamena se aktivira kada posle skraćenice otkucate razmak, samo za celu reč, i to samo u poljima Opis problema, Napomena za Kayako i Napomena za portal (ne u User/INC poljima niti u drugim programima). Zamenjeni tekst se ne obrađuje ponovo, pa nema petlji."));
        var search = new TextBox { PlaceholderText = "Pretraga zamena", MinWidth = 240 };
        var rows = new StackPanel { Spacing = 4 };
        var dupWarn = UiX.Caption("");

        void Render()
        {
            rows.Children.Clear();
            var q = search.Text.Trim();
            foreach (var r in list.Where(r => q.Length == 0 || r.Abbreviation.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList())
            {
                var rep = r;
                var g = new Grid { ColumnSpacing = 8 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var cb = new CheckBox { IsChecked = rep.Enabled, MinWidth = 0 };
                ToolTipService.SetToolTip(cb, "Uključeno");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cb, "Uključi zamenu " + rep.Abbreviation);
                cb.Click += (_, _) => { rep.Enabled = cb.IsChecked == true; Changed(); };
                g.Children.Add(cb);
                var ab = UiX.Text(rep.Abbreviation, 14, bold: true); Grid.SetColumn(ab, 1); g.Children.Add(ab);
                var tx = UiX.Text("→ " + rep.Text, 13, secondary: true); tx.TextTrimming = TextTrimming.CharacterEllipsis; Grid.SetColumn(tx, 2); g.Children.Add(tx);
                var btns = UiX.Row(0,
                    UiX.IconButton("", "Izmeni", async (_, _) => { await Edit(rep); }),
                    UiX.IconButton("", "Obriši", (_, _) => { list.Remove(rep); Changed(); Render(); }));
                Grid.SetColumn(btns, 3); g.Children.Add(btns);
                rows.Children.Add(g);
            }
            var d = TextExpander.DuplicateAbbreviations(list);
            dupWarn.Text = d.Count > 0 ? "Duplikati skraćenica: " + string.Join(", ", d) : "";
        }

        async Task Edit(TextReplacement? r)
        {
            var ab = new TextBox { Header = "Skraćenica (samo slova, cifre i _)", Text = r?.Abbreviation ?? "", MinWidth = 360 };
            var tx = new TextBox { Header = "Tekst", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80 };
            tx.Text = r?.Text ?? "";
            var err = UiX.Caption("");
            var ok = await UiX.Custom(r == null ? "Nova zamena" : "Izmena zamene", UiX.Column(10, ab, tx, err), "Sačuvaj", () =>
            {
                var a = ab.Text.Trim();
                if (!TextExpander.IsValidAbbreviation(a)) { err.Text = "Skraćenica nije ispravna."; return false; }
                if (list.Any(x => x != r && string.Equals(x.Abbreviation.Trim(), a, StringComparison.OrdinalIgnoreCase))) { err.Text = "Skraćenica već postoji."; return false; }
                if (string.IsNullOrEmpty(tx.Text)) { err.Text = "Tekst je obavezan."; return false; }
                return true;
            });
            if (!ok) return;
            if (r == null) list.Add(new TextReplacement { Abbreviation = ab.Text.Trim(), Text = FormatEngine.NormalizeNewlines(tx.Text) });
            else { r.Abbreviation = ab.Text.Trim(); r.Text = FormatEngine.NormalizeNewlines(tx.Text); }
            Changed();
            Render();
        }

        search.TextChanged += (_, _) => Render();
        p.Children.Add(UiX.Row(8, search, UiX.Button("Dodaj zamenu", async (_, _) => await Edit(null), "", accent: true)));
        p.Children.Add(UiX.Card(UiX.Column(6, rows, dupWarn)));

        // test polje
        var test = new TextBox { Header = "Testiranje: otkucajte skraćenicu i razmak", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
        int prev = 0; bool busy = false;
        test.TextChanged += (_, _) =>
        {
            if (busy) return;
            var t = test.Text;
            if (t.Length == prev + 1 && S.ReplacementsEnabled)
            {
                var r = TextExpander.TryExpand(t, test.SelectionStart, list);
                if (r != null) { busy = true; test.Text = r.Text; test.SelectionStart = Math.Min(r.CaretIndex, test.Text.Length); busy = false; }
            }
            prev = test.Text.Length;
        };
        p.Children.Add(test);
        Render();
    }

    // ================================================================== Čuvanje podataka

    private static readonly (string Label, int Days)[] RetentionOptions =
    {
        ("24 sata", 1), ("3 dana", 3), ("7 dana", 7), ("14 dana", 14), ("30 dana", 30), ("Proizvoljan broj dana", -1), ("Isključeno (bez automatskog brisanja)", 0),
    };

    private void BuildStorage(StackPanel p)
    {
        var st = S.Storage;
        var combo = new ComboBox { Header = "Rok čuvanja istorije (od poslednjeg uspešnog upisa/ažuriranja)", MinWidth = 320 };
        foreach (var o in RetentionOptions) combo.Items.Add(o.Label);
        var custom = new NumberBox { Header = "Broj dana", Minimum = 1, Maximum = 3650, SmallChange = 1, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 180 };
        int idx = Array.FindIndex(RetentionOptions, o => o.Days == st.RetentionDays);
        if (idx < 0) { idx = 5; custom.Value = st.RetentionDays; } else custom.Value = Math.Max(1, st.RetentionDays);
        combo.SelectedIndex = idx;
        custom.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;

        async Task Apply(int days)
        {
            if (days == st.RetentionDays) return;
            st.RetentionDays = days;
            Changed();
            await _w.RunCleanupAsync(); // čišćenje odmah posle promene roka
            _w.ShowToast("Rok čuvanja je promenjen");
        }
        combo.SelectionChanged += async (_, _) =>
        {
            var o = RetentionOptions[Math.Max(0, combo.SelectedIndex)];
            custom.Visibility = o.Days == -1 ? Visibility.Visible : Visibility.Collapsed;
            if (o.Days >= 0) await Apply(o.Days);
            else if (!double.IsNaN(custom.Value)) await Apply((int)custom.Value);
        };
        custom.ValueChanged += async (_, _) => { if (!double.IsNaN(custom.Value) && combo.SelectedIndex == 5) await Apply((int)Math.Clamp(custom.Value, 1, 3650)); };
        p.Children.Add(combo);
        p.Children.Add(custom);
        p.Children.Add(UiX.Caption("Čišćenje se izvršava pri pokretanju, na svakih 10 minuta i odmah posle promene roka. Ne briše aktivne tabove, šablone, podešavanja ni zbirnu statistiku. Zatvoreni tabovi i Undo podaci podležu istom roku."));

        p.Children.Add(UiX.Header("Lokacija i zaštita podataka"));
        p.Children.Add(UiX.Text(AppServices.DataDir, 13, wrap: true));
        p.Children.Add(UiX.Caption(
            "• Svi podaci su lokalni; aplikacija ne koristi internet, naloge ni servere i ne šalje telemetriju.\n" +
            "• Polja unosa (user, INC, opis, napomene) u bazi notemanager.db su šifrovana AES-256-GCM ključem. Ključ (key.dat) je zaštićen Windows DPAPI-jem i može ga otvoriti samo isti Windows korisnik na ovom računaru.\n" +
            "• Nešifrovano se čuvaju samo interni identifikatori, vremena i kategorija/status/pozvan (za filtere i statistiku), kao i podešavanja (settings.json) — uključujući šablone i zamene teksta.\n" +
            "• Brisanje: SQLite secure_delete prepisuje obrisane zapise, a WAL dnevnik se posle brisanja sažima (checkpoint). Na SSD diskovima i u kopijama sistema (Shadow Copy, OneDrive, backup) fizičko uklanjanje starih blokova nije moguće garantovati niti proveriti; zato su podaci šifrovani.\n" +
            "• Dnevnik grešaka (logs\\errors.log) beleži samo tip greške, nikada sadržaj unosa.\n" +
            "• Windows clipboard istorija (Win+V) ili sinhronizacija clipboarda mogu zadržati kopirani tekst; aplikacija ne menja sistemska podešavanja. Lokalno čuvanje mora biti u skladu sa pravilima firme."));
        p.Children.Add(UiX.Row(8,
            UiX.Button("Otvori folder sa podacima", (_, _) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{AppServices.DataDir}\"") { UseShellExecute = true }); } catch { }
            }, ""),
            UiX.Button("Obriši celu istoriju", async (_, _) =>
            {
                if (!await UiX.Confirm("Obrisati celu istoriju?", "Briše se cela istorija i lista zatvorenih tabova. Ova radnja se ne može poništiti. Aktivni tabovi, šabloni, podešavanja i zbirna statistika ostaju.", "Obriši sve", "Otkaži", destructive: true)) return;
                await Task.Run(() => _w.Services.Db.DeleteAllHistory());
                _w.ShowToast("Istorija je obrisana");
            }, "")));
    }

    // ================================================================== Obaveštenja

    private void BuildNotifications(StackPanel p)
    {
        var n = S.Notifications;
        p.Children.Add(UiX.Toggle("Kratko obaveštenje posle kopiranja („CRM – uspešno kopirano“)", n.CopyToastEnabled, v => { n.CopyToastEnabled = v; Changed(); }));
        var secs = new NumberBox { Header = "Trajanje (sekundi)", Minimum = 0.5, Maximum = 30, SmallChange = 0.5, Value = n.CopyToastSeconds, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 200 };
        secs.ValueChanged += (_, _) => { if (!double.IsNaN(secs.Value)) { n.CopyToastSeconds = Math.Clamp(secs.Value, 0.5, 30); Changed(); } };
        p.Children.Add(secs);
        p.Children.Add(UiX.Caption("Greške pri kopiranju se uvek prikazuju. Obaveštenje nije modalni prozor i ne traži klik na OK."));
        p.Children.Add(UiX.Button("Prikaži primer", (_, _) => _w.ShowToast("CRM – uspešno kopirano"), ""));
    }

    // ================================================================== Izgled

    private void BuildAppearance(StackPanel p)
    {
        var a = S.Appearance;
        var rb = new RadioButtons { Header = "Tema" };
        rb.Items.Add("Sistemska");
        rb.Items.Add("Svetla");
        rb.Items.Add("Tamna");
        rb.SelectedIndex = (int)a.Theme;
        rb.SelectionChanged += (_, _) => { a.Theme = (ThemeMode)Math.Max(0, rb.SelectedIndex); _w.ApplyTheme(); Changed(); };
        p.Children.Add(rb);
        p.Children.Add(UiX.Toggle("Kompaktni režim (manji razmaci i visina polja; tabovi, sva polja, Copy, Clear i Undo ostaju)", a.Compact, v => { a.Compact = v; _w.ApplyCompact(); Changed(); }));
    }

    // ================================================================== Export / Import

    private void BuildTransfer(StackPanel p)
    {
        p.Children.Add(UiX.Caption("Izvoz sadrži menije, boje, Copy formate, šablone, zamene, prečice, temu, obaveštenja, rok istorije i opšta podešavanja. NE sadrži istoriju, aktivne tabove, INC brojeve iz unosa, napomene ni ključeve za šifrovanje."));
        p.Children.Add(UiX.Row(8,
            UiX.Button("Izvezi podešavanja…", async (_, _) => await Export(), "", accent: true),
            UiX.Button("Uvezi podešavanja…", async (_, _) => await Import(), "")));
        p.Children.Add(UiX.Header("Fabrička podešavanja"));
        p.Children.Add(UiX.Caption("Vraća sva podešavanja, menije, formate, šablone, zamene i prečice na početne vrednosti. Pre toga se pravi rezervna kopija. Istorija, aktivni tabovi i statistika se ne menjaju."));
        p.Children.Add(UiX.Button("Vrati fabrička podešavanja", async (_, _) =>
        {
            if (!await UiX.Confirm("Vratiti fabrička podešavanja?", "Trenutna podešavanja biće zamenjena početnim (rezervna kopija se čuva u folderu sa podacima).", "Vrati", "Otkaži", destructive: true)) return;
            try { _w.Services.SettingsStore.Backup(); } catch (Exception ex) { Log.Error("backup", ex); }
            var fresh = new AppSettings { Window = S.Window };
            _w.Services.Settings = fresh;
            await _w.Services.SaveSettingsAsync();
            await _w.ApplyAllSettings();
            _w.ShowToast("Fabrička podešavanja su vraćena");
            Show("transfer");
        }, ""));
    }

    private async Task Export()
    {
        if (!await UiX.Confirm("Izvoz podešavanja", "Šabloni i zamene teksta mogu sadržati poverljiv tekst koji ste sami uneli. Proverite gde čuvate i kome šaljete izvezeni fajl.", "Nastavi", "Otkaži"))
            return;
        var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "NoteManager-podesavanja" };
        picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _w.Hwnd);
        var file = await picker.PickSaveFileAsync();
        if (file == null) return;
        try
        {
            await Windows.Storage.FileIO.WriteTextAsync(file, ConfigTransfer.Export(S));
            _w.ShowToast("Podešavanja su izvezena");
        }
        catch (Exception ex) { Log.Error("export", ex); _w.ShowToast("Izvoz nije uspeo.", error: true); }
    }

    private async Task Import()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _w.Hwnd);
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        string json;
        try
        {
            var props = await file.GetBasicPropertiesAsync();
            if (props.Size > 5_000_000) { await UiX.Info("Uvoz odbijen", "Fajl je prevelik."); return; }
            json = await Windows.Storage.FileIO.ReadTextAsync(file);
        }
        catch (Exception ex) { Log.Error("import-read", ex); await UiX.Info("Uvoz nije uspeo", "Fajl nije moguće pročitati."); return; }

        var r = ConfigTransfer.Parse(json, S);
        if (r.Settings == null)
        {
            await UiX.Info("Uvoz odbijen", "Fajl nije uvezen jer sadrži greške:\n\n• " + string.Join("\n• ", r.Errors.Take(20)));
            return;
        }
        var msg = "Trenutna podešavanja biće zamenjena uvezenim (pre toga se pravi rezervna kopija). Istorija i aktivni unosi se ne menjaju.";
        if (r.Warnings.Count > 0) msg += "\n\nUpozorenja:\n• " + string.Join("\n• ", r.Warnings);
        if (!await UiX.Confirm("Uvesti podešavanja?", msg, "Uvezi", "Otkaži")) return;
        try { _w.Services.SettingsStore.Backup(); } catch (Exception ex) { Log.Error("backup", ex); }
        _w.Services.Settings = r.Settings;
        await _w.Services.SaveSettingsAsync();
        await _w.ApplyAllSettings();
        _w.ShowToast("Podešavanja su uvezena");
        Show("transfer");
    }

    // ================================================================== O aplikaciji

    // ================================================================== Ažuriranja

    private void BuildUpdates(StackPanel p)
    {
        var u = _w.Updates;
        var current = UiX.Text("", 14);
        var available = UiX.Text("", 14);
        var status = UiX.Caption("");
        var notes = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var notesCard = UiX.Card(UiX.Column(6, UiX.Text("Novosti u novoj verziji", 14, bold: true), notes));
        var checkBtn = UiX.Button("Proveri ažuriranja", async (_, _) => await _w.CheckForUpdatesAsync(silent: false), "");
        var updateBtn = UiX.Button("Ažuriraj sada", async (_, _) => await _w.UpdateNowAsync(), "", accent: true);

        void Render()
        {
            current.Text = "Trenutna verzija: " + u.CurrentVersion;
            var av = u.AvailableVersion;
            available.Text = "Dostupna verzija: " + (av ?? (u.LastCheck == null ? "— (provera nije rađena)" : "nema novije"));
            notes.Text = MainWindow.NotesToText(u.AvailableNotes);
            notesCard.Visibility = av != null ? Visibility.Visible : Visibility.Collapsed;
            updateBtn.Visibility = av != null ? Visibility.Visible : Visibility.Collapsed;
            checkBtn.IsEnabled = updateBtn.IsEnabled = !u.Busy && u.CanUpdate;
            status.Text = u.Busy ? "Rad u toku…"
                : u.LastError ?? (u.LastCheck is { } lc ? $"Poslednja provera: {lc:dd.MM.yyyy HH:mm}" : "");
        }
        Action onChange = () => DispatcherQueue.TryEnqueue(Render);
        u.StateChanged += onChange;
        Unloaded += (_, _) => u.StateChanged -= onChange;

        p.Children.Add(current);
        p.Children.Add(available);
        p.Children.Add(UiX.Row(8, checkBtn, updateBtn));
        p.Children.Add(status);
        p.Children.Add(notesCard);
        if (u.BlockedByForeignPackage)
        {
            p.Children.Add(new InfoBar
            {
                Severity = InfoBarSeverity.Warning, IsOpen = true, IsClosable = false,
                Title = "Ažuriranje je isključeno",
                Message = "Note Manager je pokrenut iz druge aplikacije, pa Windows njegove podatke možda čuva u odvojenoj kopiji. " +
                          "Zatvorite ga (ikonica pored sata → Izlaz) i pokrenite prečicom sa radne površine ili iz Start menija.",
            });
        }
        else if (!u.IsInstalled)
        {
            p.Children.Add(new InfoBar
            {
                Severity = InfoBarSeverity.Warning, IsOpen = true, IsClosable = false,
                Title = "Ova kopija se ne može ažurirati automatski",
                Message = "Automatsko ažuriranje radi samo kada je Note Manager instaliran preko NoteManagerApp-win-Setup.exe sa GitHub stranice Releases. " +
                          "Instalirajte ga jednom — tabovi, istorija i podešavanja ostaju sačuvani, a stara instalacija se uklanja automatski.",
            });
            p.Children.Add(new HyperlinkButton { Content = "Otvori stranicu sa verzijama (GitHub Releases)", NavigateUri = new Uri(UpdateService.RepoUrl + "/releases/latest") });
        }
        p.Children.Add(UiX.Toggle("Automatski proveravaj ažuriranja (pri pokretanju i na svakih 6 sati)", S.Updates.AutoCheck, v => { S.Updates.AutoCheck = v; Changed(); }));
        p.Children.Add(UiX.Caption(
            "• Ažuriranja se preuzimaju direktno sa javnog GitHub repozitorijuma, bez naloga i prijave. Instalacija uvek traži vašu potvrdu.\n" +
            "• Pre instalacije se proverava SHA256 i digitalni potpis paketa (ECDSA P-256). Paket bez važećeg potpisa se odbija i ništa se ne menja.\n" +
            "• Pre instalacije se pravi rezervna kopija podataka u folderu backups (čuvaju se poslednje 3). Ako instalacija ne uspe, ostaje prethodna verzija.\n" +
            "• Podaci (tabovi, istorija, statistika, podešavanja) su odvojeni od programa i ne menjaju se pri ažuriranju."));
        if (S.Updates.SkippedVersion != null)
            p.Children.Add(UiX.Button($"Ponovo prikazuj obaveštenje za verziju {S.Updates.SkippedVersion}", (_, _) => { S.Updates.SkippedVersion = null; Changed(); Show("updates"); }, ""));
        Render();
    }

    private void BuildAbout(StackPanel p)
    {
        var ver = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        p.Children.Add(UiX.Text("Note Manager", 20, bold: true));
        p.Children.Add(UiX.Text("Verzija " + ver, 14));
        p.Children.Add(UiX.Caption(
            $".NET {Environment.Version} · Windows App SDK / WinUI 3 · SQLite (Microsoft.Data.Sqlite)\n" +
            $"OS: {Environment.OSVersion.VersionString} · {(Environment.Is64BitProcess ? "x64" : "x86")}\n" +
            $"Folder sa podacima: {AppServices.DataDir}\n" +
            $"Šema podešavanja: {AppSettings.CurrentSchemaVersion} · Šema baze: {Core.Data.NoteDatabase.SchemaVersion}"));
        var result = UiX.Caption("");
        p.Children.Add(UiX.Button("Proveri bazu podataka", async (_, _) =>
        {
            var s = await Task.Run(() => _w.Services.Db.GetIntegrity());
            var count = await Task.Run(() => _w.Services.Db.HistoryCount());
            result.Text = s == "ok" ? $"Baza je ispravna. Zapisa u istoriji: {count}." : "Provera baze: " + s;
        }, ""));
        p.Children.Add(result);
    }
}
