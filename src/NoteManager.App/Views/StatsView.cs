using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Data;

namespace NoteManager.App.Views;

/// <summary>Zbirna statistika (bez user-a, INC brojeva i napomena): danas i od poslednjeg ručnog reseta.</summary>
internal sealed class StatsView : UserControl
{
    private readonly MainWindow _w;
    private readonly Grid _cards = new() { ColumnSpacing = 16, RowSpacing = 16 };

    public StatsView(MainWindow w)
    {
        _w = w;
        _cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var root = UiX.Column(12,
            UiX.Row(8,
                UiX.Button("Resetuj brojač (početak smene)", async (_, _) => { if (await _w.ResetCounterAsync()) await Reload(); }, ""),
                UiX.Button("Osveži", async (_, _) => await Reload(), "")),
            UiX.Caption("Unos se računa jednom, posle prvog uspešnog glavnog Copy-a. Ponovno kopiranje, sva tri dugmeta, ponovno otvaranje iz istorije, Clear i Undo ne povećavaju broj. Promena statusa, kategorije ili Pozvan ažurira već uračunat unos. Statistika se ne briše čišćenjem istorije."),
            _cards);
        root.Padding = new Thickness(16, 4, 16, 16);
        root.MaxWidth = 1100;
        root.HorizontalAlignment = HorizontalAlignment.Left;
        Content = new ScrollViewer { Content = root };
        Loaded += async (_, _) => await Reload();
    }

    private async Task Reload()
    {
        try
        {
            var db = _w.Services.Db;
            var (today, sinceReset, resetAt) = await Task.Run(() =>
            {
                var midnight = new DateTimeOffset(DateTime.Today);
                var r = db.StatsResetAt;
                return (db.GetStats(midnight), db.GetStats(r), r);
            });
            _cards.Children.Clear();
            var a = Card("Danas", today);
            var b = Card(resetAt.ToUnixTimeMilliseconds() <= 0 ? "Od početka (reset nije rađen)" : $"Od reseta ({resetAt:dd.MM. HH:mm})", sinceReset);
            _cards.Children.Add(a);
            _cards.Children.Add(b);
            Grid.SetColumn(b, 1);
        }
        catch (Exception ex) { Log.Error("stats", ex); }
    }

    private FrameworkElement Card(string title, StatsSnapshot s)
    {
        var col = UiX.Column(6, UiX.Header(title));
        void Line(string label, int v, bool big = false)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(UiX.Text(label, big ? 15 : 14, bold: big));
            var n = UiX.Text(v.ToString(), big ? 20 : 14, bold: true);
            Grid.SetColumn(n, 1);
            g.Children.Add(n);
            col.Children.Add(g);
        }
        Line("Ukupno obrađenih unosa", s.Total, true);
        Line("Rešeni", s.Resolved);
        Line("Pozvan = Da", s.CalledYes);
        Line("Izdati tereni", s.FieldIssued);

        col.Children.Add(UiX.Text("Po statusu", 13, bold: true, secondary: true));
        if (s.ByStatus.Count == 0) col.Children.Add(UiX.Caption("—"));
        foreach (var kv in s.ByStatus.OrderByDescending(k => k.Value))
        {
            var row = UiX.Row(8, UiX.Dot(_w.S.Menus.ColorFor(kv.Key == "(bez statusa)" ? "" : kv.Key)), UiX.Text($"{kv.Key}: {kv.Value}", 13));
            col.Children.Add(row);
        }
        col.Children.Add(UiX.Text("Po kategoriji", 13, bold: true, secondary: true));
        if (s.ByCategory.Count == 0) col.Children.Add(UiX.Caption("—"));
        foreach (var kv in s.ByCategory.OrderByDescending(k => k.Value))
            col.Children.Add(UiX.Text($"{kv.Key}: {kv.Value}", 13));
        return UiX.Card(col);
    }
}
