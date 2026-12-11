using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteManager.App.Ui;
using NoteManager.Core.Config;

namespace NoteManager.App.Views;

/// <summary>Šabloni: dodavanje, naziv, izmena, brisanje, pretraga i redosled.</summary>
internal sealed class TemplatesView : UserControl
{
    private readonly MainWindow _w;
    private readonly TextBox _search = new() { PlaceholderText = "Pretraga šablona", MinWidth = 260 };
    private readonly StackPanel _list = new() { Spacing = 8 };

    public TemplatesView(MainWindow w)
    {
        _w = w;
        _search.TextChanged += (_, _) => Render();
        var top = UiX.Column(10,
            UiX.Caption("Šabloni su dostupni preko dugmeta „Šabloni“ uz napomenu za Kayako i napomenu za portal. Šablon se ubacuje na poziciju kursora ili zamenjuje ceo sadržaj (uz potvrdu)."),
            UiX.Row(8, _search, UiX.Button("Dodaj šablon", async (_, _) => await Edit(null), "", accent: true)));
        var root = UiX.Column(12, top, _list);
        root.Padding = new Thickness(16, 4, 16, 16);
        root.MaxWidth = 1000;
        root.HorizontalAlignment = HorizontalAlignment.Left;
        Content = new ScrollViewer { Content = root };
        Render();
    }

    private List<NoteTemplate> T => _w.S.Templates;

    private void Render()
    {
        _list.Children.Clear();
        var q = _search.Text.Trim();
        var items = T.Where(t => q.Length == 0 || t.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || t.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (items.Count == 0) _list.Children.Add(UiX.Caption(T.Count == 0 ? "Nema šablona. Dodajte prvi šablon." : "Nema rezultata pretrage."));
        foreach (var t in items)
        {
            var g = new Grid { ColumnSpacing = 8 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(UiX.Column(4, UiX.Text(t.Name, 14, bold: true), UiX.Text(t.Text, 13, secondary: true, wrap: true)));
            var tpl = t;
            var buttons = UiX.Row(2,
                UiX.IconButton("", "Pomeri gore", (_, _) => Move(tpl, -1)),
                UiX.IconButton("", "Pomeri dole", (_, _) => Move(tpl, 1)),
                UiX.IconButton("", "Izmeni", async (_, _) => await Edit(tpl)),
                UiX.IconButton("", "Obriši", async (_, _) => await Delete(tpl)));
            Grid.SetColumn(buttons, 1);
            g.Children.Add(buttons);
            _list.Children.Add(UiX.Card(g));
        }
    }

    private void Move(NoteTemplate t, int d)
    {
        int i = T.IndexOf(t), j = i + d;
        if (i < 0 || j < 0 || j >= T.Count) return;
        (T[i], T[j]) = (T[j], T[i]);
        Save();
    }

    private async Task Edit(NoteTemplate? t)
    {
        var name = new TextBox { Header = "Naziv", Text = t?.Name ?? "", MinWidth = 380 };
        var text = new TextBox { Header = "Tekst", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120 };
        text.Text = t?.Text ?? ""; // posle AcceptsReturn, da se višeredni tekst ne odseče
        var err = UiX.Caption("");
        var ok = await UiX.Custom(t == null ? "Novi šablon" : "Izmena šablona", UiX.Column(10, name, text, err), "Sačuvaj", () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { err.Text = "Naziv je obavezan."; return false; }
            if (T.Any(x => x != t && string.Equals(x.Name.Trim(), name.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            { err.Text = "Šablon sa tim nazivom već postoji."; return false; }
            return true;
        });
        if (!ok) return;
        if (t == null) T.Add(new NoteTemplate { Name = name.Text.Trim(), Text = text.Text });
        else { t.Name = name.Text.Trim(); t.Text = text.Text; }
        Save();
    }

    private async Task Delete(NoteTemplate t)
    {
        if (!await UiX.Confirm("Obrisati šablon?", $"Šablon „{t.Name}“ će biti obrisan.", "Obriši", "Otkaži", destructive: true)) return;
        T.Remove(t);
        Save();
    }

    private void Save()
    {
        _ = _w.Services.SaveSettingsAsync();
        Render();
    }
}
