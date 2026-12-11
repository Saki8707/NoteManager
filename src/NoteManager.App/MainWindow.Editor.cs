using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteManager.App.Interop;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Formatting;
using NoteManager.Core.Models;
using NoteManager.Core.Parsing;
using NoteManager.Core.Services;
using NoteManager.Core.Text;

namespace NoteManager.App;

public sealed partial class MainWindow
{
    private bool _loading;
    private bool _expanding;
    private readonly Dictionary<TextBox, int> _prevLen = new();
    private readonly Dictionary<string, string> _dupDismissed = new();

    private void InitEditor()
    {
        RefreshMenus();

        void Bind(TextBox box, Action<NoteFields, string> set, bool multiline, bool expand)
        {
            box.TextChanged += (_, _) =>
            {
                if (_loading || _active == null) return;
                if (expand && !_expanding) TryExpand(box);
                set(_active.Fields, box.Text);
                OnFieldsChanged();
            };
            box.LostFocus += (_, _) => CleanField(box, multiline);
            _prevLen[box] = 0;
        }
        Bind(UserBox, (f, v) => f.User = v, false, false);
        Bind(IncBox, (f, v) => f.Inc = v, false, false);
        Bind(ProblemBox, (f, v) => f.Problem = v, true, true);
        Bind(KayakoBox, (f, v) => f.KayakoNote = v, true, true);
        Bind(PortalBox, (f, v) => f.PortalNote = v, true, true);
        PasteBox.TextChanged += (_, _) =>
        {
            if (_loading || _active == null) return;
            _active.Fields.Paste = PasteBox.Text;
            ScheduleSave();
        };
        PasteBox.GotFocus += (_, _) => { if (S.Appearance.Compact) PasteBox.MaxHeight = 90; };
        PasteBox.LostFocus += (_, _) => { if (S.Appearance.Compact) PasteBox.MaxHeight = 34; };
        IncBox.LostFocus += async (_, _) => await OnIncCommitted();

        ApplyCopyButtons();

        void BindCombo(ComboBox c, Action<NoteFields, string> set)
        {
            c.SelectionChanged += (_, _) =>
            {
                if (_loading || _active == null) return;
                set(_active.Fields, c.SelectedItem as string ?? "");
                OnFieldsChanged();
            };
        }
        BindCombo(CategoryBox, (f, v) => f.Category = v);
        BindCombo(StatusBox, (f, v) => f.Status = v);
        BindCombo(CalledBox, (f, v) => f.Called = v);

        KayakoTemplatesButton.Flyout = BuildTemplatesFlyout(KayakoBox);
        PortalTemplatesButton.Flyout = BuildTemplatesFlyout(PortalBox);
    }

    /// <summary>Dugmad za pojedinačno kopiranje pored polja (podesivo u Opštim podešavanjima).</summary>
    internal void ApplyCopyButtons()
    {
        var v = S.General.QuickCopy ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new FrameworkElement[] { CopyUserButton, CopyIncButton, CopyProblemButton, CopyKayakoNoteButton, CopyPortalNoteButton,
                                                   CopyCategoryButton, CopyStatusButton, CopyCalledButton })
            b.Visibility = v;
    }

    /// <summary>Puni padajuće menije iz podešavanja. Prazna vrednost je uvek prva.</summary>
    internal void RefreshMenus()
    {
        _loading = true;
        Fill(CategoryBox, S.Menus.Categories, _active?.Fields.Category);
        Fill(StatusBox, S.Menus.Statuses, _active?.Fields.Status);
        Fill(CalledBox, S.Menus.Called, _active?.Fields.Called);
        _loading = false;
    }

    /// <summary>Stara vrednost koja više nije u meniju ostaje vidljiva i sačuvana.</summary>
    private static void Fill(ComboBox c, IEnumerable<string> options, string? current)
    {
        var items = new List<string> { "" };
        items.AddRange(options.Where(o => !string.IsNullOrEmpty(o)));
        if (!string.IsNullOrEmpty(current) && !items.Contains(current)) items.Add(current);
        c.ItemsSource = items;
        c.SelectedItem = current ?? "";
    }

    private void LoadTabIntoEditor(TabState t)
    {
        _loading = true;
        try
        {
            SetBox(UserBox, t.Fields.User);
            SetBox(IncBox, t.Fields.Inc);
            SetBox(ProblemBox, t.Fields.Problem);
            SetBox(KayakoBox, t.Fields.KayakoNote);
            SetBox(PortalBox, t.Fields.PortalNote);
            PasteBox.Text = t.Fields.Paste ?? "";
            Fill(CategoryBox, S.Menus.Categories, t.Fields.Category);
            Fill(StatusBox, S.Menus.Statuses, t.Fields.Status);
            Fill(CalledBox, S.Menus.Called, t.Fields.Called);
        }
        finally { _loading = false; }
        UpdateIncWarning();
        UpdateIndicators();
        UpdateUndoButton();
        UpdateEntryState();
    }

    private void SetBox(TextBox b, string? v)
    {
        v ??= "";
        if (FormatEngine.NormalizeNewlines(b.Text) != FormatEngine.NormalizeNewlines(v)) b.Text = v;
        _prevLen[b] = b.Text.Length;
    }

    private void OnFieldsChanged()
    {
        if (_active == null) return;
        _active.LastActivity = DateTimeOffset.Now;
        UpdateTabHeader(_active);
        UpdateIndicators();
        UpdateIncWarning();
        ScheduleSave();
    }

    internal void UpdateIndicators()
    {
        if (_active == null) return;
        SetIndicator(CrmCheck, CopyCrmButton, EntryLogic.IndicatorOn(_active, CopyKind.Crm, S.Formats), "Copy CRM");
        SetIndicator(KayakoCheck, CopyKayakoButton, EntryLogic.IndicatorOn(_active, CopyKind.Kayako, S.Formats), "Copy Kayako");
        SetIndicator(ExcelCheck, CopyExcelButton, EntryLogic.IndicatorOn(_active, CopyKind.Excel, S.Formats), "Copy Excel");
    }

    private static void SetIndicator(FontIcon check, Button b, bool on, string name)
    {
        check.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        b.BorderBrush = on ? new Microsoft.UI.Xaml.Media.SolidColorBrush(UiX.ParseColor("#22C55E")) : null;
        b.BorderThickness = on ? new Thickness(1.5) : new Thickness(1);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, on ? name + " (kopirano)" : name);
        if (!on) b.ClearValue(Control.BorderBrushProperty);
    }

    private void UpdateUndoButton() => UndoClearButton.IsEnabled = _active?.Undo != null;

    private void UpdateEntryState()
    {
        EntryStateText.Text = _active?.Counted == true ? "Unos je uračunat" : "";
    }

    // ------------------------------------------------------------------ INC validacija i duplikati

    private void UpdateIncWarning()
    {
        var c = IncValidator.Check(_active?.Fields.Inc);
        IncWarningPanel.Visibility = c.IsWarning ? Visibility.Visible : Visibility.Collapsed;
        IncWarningText.Text = c.Message;
        AddIncPrefixButton.Visibility = c.Status == IncStatus.MissingPrefix ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddIncPrefix_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var n = IncValidator.Normalize(_active.Fields.Inc);
        if (IncValidator.Check(n).Status == IncStatus.MissingPrefix) SetIncValue("INC" + n);
        _ = CheckDuplicates(_active);
    }

    private void SetIncValue(string v)
    {
        IncBox.Text = v; // TextChanged ažurira model
    }

    private async Task OnIncCommitted()
    {
        if (_active == null) return;
        var n = IncValidator.Normalize(_active.Fields.Inc);
        if (n != _active.Fields.Inc) SetIncValue(n);
        UpdateIncWarning();
        await CheckDuplicates(_active);
    }

    /// <summary>Provera duplikata po normalizovanom INC broju u otvorenim tabovima i istoriji. Ne zabranjuje duplikate.</summary>
    private async Task CheckDuplicates(TabState tab)
    {
        var key = IncValidator.DuplicateKey(tab.Fields.Inc);
        if (key == null) return;
        if (_dupDismissed.TryGetValue(tab.TabId, out var dismissed) && dismissed == key) return;
        var openDup = _tabs.Where(t => t != tab && IncValidator.DuplicateKey(t.Fields.Inc) == key).ToList();
        List<string> histIds;
        try { histIds = await Task.Run(() => Services.Db.FindHistoryByInc(key, tab.EntryId)); }
        catch (Exception ex) { Log.Error("dup-check", ex); histIds = new(); }
        histIds = histIds.Where(id => _tabs.All(t => t.EntryId != id)).ToList();
        if (openDup.Count == 0 && histIds.Count == 0) return;
        if (_active != tab) return;

        var parts = new List<string>();
        if (openDup.Count > 0) parts.Add("u otvorenom tabu „" + string.Join("“, „", openDup.Select(t => t.AutoTitle)) + "“");
        if (histIds.Count > 0) parts.Add($"u istoriji ({histIds.Count} {(histIds.Count == 1 ? "zapis" : "zapisa")})");
        ShowMessage(InfoBarSeverity.Informational, "INC već postoji", $"{key} se već nalazi {string.Join(" i ", parts)}.",
            ("Otvori postojeći", async () =>
            {
                if (openDup.Count > 0) { SelectTab(openDup[0]); return; }
                var h = await Task.Run(() => Services.Db.GetHistoryEntry(histIds[0]));
                if (h != null) await OpenHistoryEntry(h);
            }),
            ("Nastavi novi", () => _dupDismissed[tab.TabId] = key));
    }

    // ------------------------------------------------------------------ prepoznavanje

    private async void Recognize_Click(object sender, RoutedEventArgs e) => await RecognizeAsync();

    internal async Task RecognizeAsync()
    {
        if (_active == null) return;
        var tab = _active;
        var r = PasteParser.Parse(tab.Fields.Paste);
        if (r.NothingFound)
        {
            ShowMessage(InfoBarSeverity.Informational, "Prepoznavanje", string.IsNullOrWhiteSpace(tab.Fields.Paste)
                ? "Prvo nalepite podatke u polje za lepljenje."
                : "U nalepljenom tekstu nije pronađen INC broj, user ni napomena. Unesite ih ručno.");
            return;
        }
        var notes = new List<string>();

        string? inc = r.Inc;
        if (r.IncAmbiguous)
            inc = await UiX.Choose("Više INC brojeva", "U tekstu je pronađeno više INC brojeva. Izaberite koji se odnosi na ovaj unos:", r.IncCandidates);
        else if (inc == null && r.BareNumberCandidates.Count > 0)
        {
            var opts = r.BareNumberCandidates.Select(n => "INC" + n).ToList();
            inc = opts.Count == 1
                ? (await UiX.Confirm("Broj bez prefiksa", $"Pronađen je broj {r.BareNumberCandidates[0]} bez prefiksa INC. Upisati ga kao {opts[0]}?", "Upiši", "Ne") ? opts[0] : null)
                : await UiX.Choose("Brojevi bez prefiksa", "Pronađeno je više brojeva od 12 cifara. Izaberite INC broj:", opts);
        }
        if (_active != tab) return;
        if (inc != null && await ApplyRecognized(tab, "INC broj", tab.Fields.Inc, IncValidator.Normalize(inc), SetIncValue)) notes.Add("INC");

        if (r.User != null)
        {
            if (await ApplyRecognized(tab, "User", tab.Fields.User, r.User, v => UserBox.Text = v)) notes.Add("user");
        }
        else if (r.UserAmbiguous)
            ShowMessage(InfoBarSeverity.Warning, "User nije jednoznačan",
                $"Mogući korisnici: {string.Join(", ", r.UserCandidates)}. Unesite user ručno.");

        if (r.Note != null && _active == tab &&
            await ApplyRecognized(tab, "Napomena za Kayako", tab.Fields.KayakoNote, r.Note, v => KayakoBox.Text = v))
            notes.Add("napomena za Kayako");

        if (notes.Count > 0 && !r.UserAmbiguous) ShowToast("Prepoznato: " + string.Join(", ", notes));
        else if (notes.Count == 0 && !r.UserAmbiguous && !MessageBar.IsOpen) ShowToast("Polja već sadrže prepoznate vrednosti");
        if (inc != null) await CheckDuplicates(tab);
    }

    /// <summary>Upisuje prepoznatu vrednost; različitu postojeću vrednost menja samo uz potvrdu.</summary>
    private async Task<bool> ApplyRecognized(TabState tab, string label, string current, string value, Action<string> set)
    {
        var cur = FormatEngine.NormalizeNewlines(current ?? "").Trim();
        var val = FormatEngine.NormalizeNewlines(value);
        if (cur == val) return false;
        if (cur.Length > 0 && !string.Equals(IncValidator.Normalize(cur), val, StringComparison.Ordinal))
        {
            static string Short(string s) => s.Length > 120 ? s[..120] + "…" : s;
            if (!await UiX.Confirm($"Zameniti {label}?", $"Polje {label} već sadrži „{Short(cur)}“. Zameniti prepoznatom vrednošću „{Short(val)}“?", "Zameni", "Zadrži postojeće"))
                return false;
        }
        if (_active != tab) return false;
        set(value);
        return true;
    }

    // ------------------------------------------------------------------ zamene i razmaci

    private void TryExpand(TextBox box)
    {
        int prev = _prevLen.GetValueOrDefault(box);
        var text = box.Text;
        _prevLen[box] = text.Length;
        if (!S.ReplacementsEnabled || text.Length != prev + 1) return;
        var r = TextExpander.TryExpand(text, box.SelectionStart, S.Replacements);
        if (r == null) return;
        _expanding = true;
        try
        {
            box.Text = r.Text;
            box.SelectionStart = Math.Min(r.CaretIndex, box.Text.Length);
            _prevLen[box] = box.Text.Length;
        }
        finally { _expanding = false; }
    }

    private void CleanField(TextBox box, bool multiline)
    {
        if (!S.General.CleanWhitespace || _active == null) return;
        var current = FormatEngine.NormalizeNewlines(box.Text);
        var cleaned = multiline ? WhitespaceCleaner.CleanMultiLine(current) : WhitespaceCleaner.CleanSingleLine(current);
        if (cleaned != current)
        {
            box.Text = cleaned;
            _prevLen[box] = box.Text.Length;
        }
    }

    /// <summary>Upisuje vrednost polja koje je trenutno u fokusu (čišćenje razmaka) pre akcije.</summary>
    private void CommitFocusedField()
    {
        foreach (var b in new[] { UserBox, IncBox })
            if (b.FocusState != FocusState.Unfocused) CleanField(b, false);
        foreach (var b in new[] { ProblemBox, KayakoBox, PortalBox })
            if (b.FocusState != FocusState.Unfocused) CleanField(b, true);
        if (IncBox.FocusState != FocusState.Unfocused && _active != null)
        {
            var n = IncValidator.Normalize(_active.Fields.Inc);
            if (n != _active.Fields.Inc) IncBox.Text = n;
        }
    }

    // ------------------------------------------------------------------ šabloni uz napomene

    private MenuFlyout BuildTemplatesFlyout(TextBox target)
    {
        var flyout = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        flyout.Opening += (_, _) =>
        {
            flyout.Items.Clear();
            if (S.Templates.Count == 0)
                flyout.Items.Add(new MenuFlyoutItem { Text = "Nema šablona", IsEnabled = false });
            foreach (var t in S.Templates)
            {
                var sub = new MenuFlyoutSubItem { Text = t.Name };
                var ins = new MenuFlyoutItem { Text = "Ubaci na poziciju kursora", Icon = new FontIcon { Glyph = "" } };
                ins.Click += (_, _) => InsertTemplate(target, t.Text, replace: false);
                var rep = new MenuFlyoutItem { Text = "Zameni ceo sadržaj", Icon = new FontIcon { Glyph = "" } };
                rep.Click += async (_, _) =>
                {
                    if (!string.IsNullOrWhiteSpace(target.Text) &&
                        !await UiX.Confirm("Zameniti sadržaj?", "Ceo postojeći tekst napomene biće zamenjen šablonom „" + t.Name + "“.", "Zameni", "Otkaži"))
                        return;
                    InsertTemplate(target, t.Text, replace: true);
                };
                sub.Items.Add(ins);
                sub.Items.Add(rep);
                ToolTipService.SetToolTip(sub, t.Text);
                flyout.Items.Add(sub);
            }
            flyout.Items.Add(new MenuFlyoutSeparator());
            var manage = new MenuFlyoutItem { Text = "Upravljaj šablonima…", Icon = new FontIcon { Glyph = "" } };
            manage.Click += (_, _) => ShowPage("templates");
            flyout.Items.Add(manage);
        };
        return flyout;
    }

    private void InsertTemplate(TextBox box, string text, bool replace)
    {
        if (replace)
        {
            box.Text = text;
        }
        else
        {
            var current = box.Text;
            int start = Math.Clamp(box.SelectionStart, 0, current.Length);
            int len = Math.Clamp(box.SelectionLength, 0, current.Length - start);
            var before = current[..start];
            if (before.Length > 0 && !char.IsWhiteSpace(before[^1])) text = " " + text;
            box.Text = before + text + current[(start + len)..];
            box.SelectionStart = start + text.Length;
        }
        _prevLen[box] = box.Text.Length;
        box.Focus(FocusState.Programmatic);
        if (replace) box.SelectionStart = box.Text.Length;
    }
}
